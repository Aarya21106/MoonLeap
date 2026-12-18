using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using MoonLeap.Brain;
using MoonLeap.Core.Brain;
using MoonLeap.Core.Settings;
using MoonLeap.Platform.Windows.Brains;
using MoonLeap.Platform.Windows.Settings;

namespace MoonLeap.Settings.ViewModels;

// The Brains page: which local and cloud language models MoonLeap may ask, and the limits on them.
public sealed partial class SettingsViewModel
{
    public static readonly IReadOnlyList<Choice> BrainModeChoices =
    [
        new("Auto (recommended) — local first, cloud for harder things", BrainMode.Auto),
        new("Local only", BrainMode.LocalOnly),
        new("Cloud only", BrainMode.CloudOnly),
    ];
    public static readonly IReadOnlyList<Choice> LocalBrainChoices =
    [
        new("Built-in (recommended)", BrainProvider.BuiltIn),
        new("Ollama", BrainProvider.Ollama), new("LM Studio", BrainProvider.LmStudio), new("llama.cpp server", BrainProvider.LlamaServer),
    ];
    public static readonly IReadOnlyList<Choice> CloudBrainChoices =
    [
        new("Groq", BrainProvider.Groq), new("OpenAI", BrainProvider.OpenAI), new("OpenRouter", BrainProvider.OpenRouter),
        new("Google Gemini", BrainProvider.Gemini), new("Anthropic (Claude)", BrainProvider.Anthropic), new("Custom", BrainProvider.Custom),
    ];

    private const int MaxDailyTokensOnSlider = 1_000_000, MinTimeoutOnSlider = 5, MaxTimeoutOnSlider = 60;

    public bool BrainsEnabled { get => _s.Brains.Enabled; set { if (Set(_s.Brains.Enabled, value, v => _s.Brains.Enabled = v)) RaiseBrainAvailability(); } }
    public bool BrainUnderstandFallback { get => _s.Brains.UnderstandFallback; set => Set(_s.Brains.UnderstandFallback, value, v => _s.Brains.UnderstandFallback = v); }
    public BrainMode BrainMode { get => _s.Brains.Mode; set { if (Set(_s.Brains.Mode, value, v => _s.Brains.Mode = v)) RaiseBrainAvailability(); } }
    public bool BrainAllowCloud { get => _s.Brains.AllowCloud; set { if (Set(_s.Brains.AllowCloud, value, v => _s.Brains.AllowCloud = v)) RaiseBrainAvailability(); } }

    public bool BrainLocalUsable => _s.Brains.Mode != BrainMode.CloudOnly;
    public bool BrainCloudUsable => _s.Brains.AllowCloud && _s.Brains.Mode != BrainMode.LocalOnly;
    public bool BrainCloudOnlyBlocked => _s.Brains.Mode == BrainMode.CloudOnly && !_s.Brains.AllowCloud;
    public string BrainLocalNote => BrainLocalUsable ? "" : "Mode is Cloud only, so local brains are not used.";
    public string BrainCloudNote => !_s.Brains.AllowCloud ? "Cloud brains are off. Turn on “Allow cloud brains” above to use one."
        : _s.Brains.Mode == BrainMode.LocalOnly ? "Mode is Local only, so cloud brains are not used." : "";

    // The sliders cover the everyday range; a larger value typed into settings.json is shown at the end of the slider and kept as it is.
    public int BrainDailyCloudTokens
    {
        get => Math.Clamp(_s.Brains.DailyCloudTokens, 0, MaxDailyTokensOnSlider);
        set { if (value != BrainDailyCloudTokens && Set(_s.Brains.DailyCloudTokens, value, v => _s.Brains.DailyCloudTokens = v)) Raise(nameof(BrainDailyCloudTokensText)); }
    }
    public string BrainDailyCloudTokensText => BrainDailyCloudTokens == 0 ? "None" : BrainDailyCloudTokens.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
    public int BrainTimeoutSeconds
    {
        get => Math.Clamp(_s.Brains.TimeoutSeconds, MinTimeoutOnSlider, MaxTimeoutOnSlider);
        set { if (value != BrainTimeoutSeconds) Set(_s.Brains.TimeoutSeconds, value, v => _s.Brains.TimeoutSeconds = v); }
    }

    private void RaiseBrainAvailability()
    {
        foreach (var n in new[] { nameof(BrainLocalUsable), nameof(BrainCloudUsable), nameof(BrainCloudOnlyBlocked), nameof(BrainLocalNote), nameof(BrainCloudNote) }) Raise(n);
        if (!BrainCloudUsable || !_s.Brains.Enabled) CloudBrain.CancelTest(); // nothing goes to the cloud once it is switched off
        if (!BrainLocalUsable || !_s.Brains.Enabled) LocalBrain.CancelTest();
    }

    private BrainSection? _localBrain, _cloudBrain;
    public BrainSection LocalBrain => _localBrain ??= new BrainSection(this, BrainTier.Local);
    public BrainSection CloudBrain => _cloudBrain ??= new BrainSection(this, BrainTier.Cloud);

    // ---- privacy apps ----

    public ObservableCollection<BrainPrivacyAppRow> BrainPrivacyApps { get; } = [];

    public void AddBrainPrivacyApp()
    {
        BrainPrivacyApps.Add(new BrainPrivacyAppRow("", PrivacyAppsChanged));
        PrivacyAppsChanged();
    }

    private bool RemoveBrainPrivacyApp(BrainPrivacyAppRow row)
    {
        if (!BrainPrivacyApps.Remove(row)) return false;
        WritePrivacyApps();
        return true;
    }

    private void PrivacyAppsChanged() { WritePrivacyApps(); QueueSave(); }

    // Blank rows are kept while editing and dropped by MoonLeapSettings.Normalize on load, like the Dictation lists.
    private void WritePrivacyApps() => _s.Brains.PrivacyApps = BrainPrivacyApps.Select(r => r.App).ToList();

    /// <summary>Builds the Brains rows and sections again after the whole settings object was replaced (load, reload, reset).</summary>
    private void RebuildBrainRows()
    {
        BrainPrivacyApps.Clear();
        foreach (var app in _s.Brains.PrivacyApps) BrainPrivacyApps.Add(new BrainPrivacyAppRow(app, PrivacyAppsChanged));
        LocalBrain.Reset();
        CloudBrain.Reset();
        FillBuiltInBrains();
    }

    private void CancelBrainTests()
    {
        _localBrain?.CancelTest();
        _cloudBrain?.CancelTest();
    }

    /// <summary>
    /// One HttpClient for every test; each call has its own time limit (from the brain clients and the test's 20 s token).
    /// Redirects are refused: following one would forward the API key header to another host.
    /// </summary>
    private static readonly HttpClient BrainHttp = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly TimeSpan BrainTestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The local or the cloud part of the page: the chosen provider, its address and model (kept per provider in
    /// <see cref="BrainSettings.Providers"/>, created on the first edit), its API key, and the "Test" result.
    /// </summary>
    public sealed class BrainSection : INotifyPropertyChanged
    {
        private readonly SettingsViewModel _owner;
        private readonly BrainTier _tier;
        private string? _addressText, _addressError, _keyHint, _keyMessage, _testStatus;
        private bool _testing, _testOk, _refillingModels;
        private CancellationTokenSource? _testCts;

        internal BrainSection(SettingsViewModel owner, BrainTier tier)
        {
            _owner = owner;
            _tier = tier;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private BrainSettings Brains => _owner._s.Brains;
        public bool IsCloud => _tier == BrainTier.Cloud;
        public IReadOnlyList<Choice> ProviderChoices => IsCloud ? CloudBrainChoices : LocalBrainChoices;
        public string ProviderName => BrainCatalog.DisplayName(Provider);
        /// <summary>MoonLeap's own brain: no address or model box, the model cards instead.</summary>
        public bool IsBuiltIn => !IsCloud && Provider == BrainProvider.BuiltIn;
        public bool ShowsModel => !IsBuiltIn;
        public string ProgramDescription => IsBuiltIn ? "MoonLeap's own brain. Pick and install a model below." : "The app that runs the model on this PC.";

        public BrainProvider Provider
        {
            get => IsCloud ? Brains.CloudProvider : Brains.LocalProvider;
            set
            {
                if (value == Provider) return;
                if (IsCloud) Brains.CloudProvider = value; else Brains.LocalProvider = value;
                _owner.QueueSave();
                Reset();
            }
        }

        private BrainProviderSettings? Entry => Brains.Providers.FirstOrDefault(p => p.Provider == Provider);

        private BrainProviderSettings EntryForEdit()
        {
            if (Entry is { } entry) return entry;
            entry = new BrainProviderSettings { Provider = Provider };
            Brains.Providers.Add(entry);
            return entry;
        }

        // ---- address ----

        /// <summary>Local servers always have an address; among the cloud providers only Custom does.</summary>
        public bool ShowsAddress => IsCloud ? Provider == BrainProvider.Custom : !IsBuiltIn;
        public string AddressPlaceholder => BrainCatalog.DefaultBaseUrl(Provider) is { Length: > 0 } url ? url : "https://your-server/v1";
        public bool ShowAddressPlaceholder => Address.Length == 0;
        public string? AddressError => _addressError;
        public bool HasAddressError => _addressError is not null;

        /// <summary>What is in the box. Empty means the provider's default address; an unsafe address is shown but never saved.</summary>
        public string Address
        {
            get => _addressText ?? Entry?.BaseUrl ?? "";
            set
            {
                value ??= "";
                if (value == Address) return;
                _addressText = value;
                var url = value.Trim();
                if (url.Length == 0 || BrainCatalog.IsSafeBaseUrl(url))
                {
                    _addressError = null;
                    if ((Entry?.BaseUrl ?? "") != url) { EntryForEdit().BaseUrl = url; _owner.QueueSave(); }
                }
                else _addressError = "Use a full address that starts with https:// (http:// only on this PC), e.g. " + AddressPlaceholder + ".";
                Raise(); Raise(nameof(ShowAddressPlaceholder)); Raise(nameof(AddressError)); Raise(nameof(HasAddressError));
            }
        }

        private string EffectiveAddress => (Entry?.BaseUrl is { Length: > 0 } url) ? url : BrainCatalog.DefaultBaseUrl(Provider);

        // ---- model ----

        public ObservableCollection<string> Models { get; } = [];

        /// <summary>Empty means the provider's default model. The editable box can report null or "" while its list is rebuilt; that is ignored.</summary>
        public string Model
        {
            get => Entry?.Model ?? "";
            set
            {
                if (value is null || _refillingModels) return;
                var model = value.Trim();
                if (model == Model) return;
                EntryForEdit().Model = model;
                _owner.QueueSave();
                Raise();
            }
        }

        public string ModelHint => BrainCatalog.DefaultModel(Provider) is { Length: > 0 } model
            ? $"Pick one, or type its name. Empty uses {model}."
            : Provider == BrainProvider.Custom ? "Type the model name your server uses, or press Test to list them."
            : IsCloud ? "Press Test to list the models, or type a name."
            : "Press Test to find the models on this PC, or type a name.";

        private void FillModels(IEnumerable<string> models)
        {
            _refillingModels = true;
            try
            {
                Models.Clear();
                foreach (var m in models) Models.Add(m);
            }
            finally { _refillingModels = false; }
            Raise(nameof(Model)); // put the typed model back after the list changed
        }

        // ---- API key (cloud only). The key is never kept here and never shown again; only its hint is. ----

        public bool NeedsKey => BrainCatalog.NeedsKey(Provider);
        public string KeyTitle => $"{ProviderName} API key";
        public string KeyDescription => NeedsKey
            ? "Stored encrypted for your Windows account only. It is never written to settings.json."
            : "Optional for a custom server. Stored encrypted for your Windows account only.";
        public bool HasKey => _keyHint is not null;
        public bool KeyOk => HasKey && _keyMessage is null;
        public string KeyStatus => _keyMessage ?? _keyHint switch { null => "No key yet", "saved" => "Key saved", var hint => $"{hint} saved" };

        public async Task SaveKeyAsync(string key)
        {
            if (!IsCloud) return;
            key = key.Trim();
            if (key.Length == 0) return;
            try
            {
                BrainKeyVault.Save(Provider, key);
                _keyMessage = null;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                _keyMessage = ex is ArgumentException ? "That does not look like an API key." : "Could not save the key.";
            }
            RefreshKey();
            if (_keyMessage is null) await TestAsync(); // like the Groq speech key: check it straight away
        }

        public void RemoveKey()
        {
            if (!IsCloud) return;
            CancelTest();
            BrainKeyVault.Delete(Provider);
            _keyMessage = null;
            RefreshKey();
            SetStatus(null, ok: false);
        }

        private void RefreshKey()
        {
            _keyHint = IsCloud ? BrainKeyVault.Hint(Provider) : null;
            Raise(nameof(HasKey)); Raise(nameof(KeyOk)); Raise(nameof(KeyStatus));
        }

        // ---- test ----

        public bool IsTesting => _testing;
        public bool CanTest => !_testing;
        public string? TestStatus => _testStatus;
        public bool HasTestStatus => _testStatus is not null;
        public bool TestOk => _testOk;

        private void SetStatus(string? text, bool ok)
        {
            _testStatus = text;
            _testOk = ok;
            Raise(nameof(TestStatus)); Raise(nameof(HasTestStatus)); Raise(nameof(TestOk));
        }

        private void SetTesting(bool testing)
        {
            _testing = testing;
            Raise(nameof(IsTesting)); Raise(nameof(CanTest));
        }

        /// <summary>
        /// Lists the provider's models (filling the model box), then asks for a one-word reply. Runs off the UI thread with a
        /// 20 second limit. The key is read from the vault only for the call and never shown or logged.
        /// </summary>
        public async Task TestAsync()
        {
            if (_testing) return;
            if (IsBuiltIn) { await TestBuiltInAsync(); return; }
            var provider = Provider;
            var name = ProviderName;
            if (HasAddressError) { SetStatus("Fix the address first.", ok: false); return; }
            var baseUrl = EffectiveAddress;
            if (baseUrl.Length == 0) { SetStatus("Type your server's address first.", ok: false); return; }
            if (!BrainCatalog.IsSafeBaseUrl(baseUrl)) { SetStatus("That address is not allowed.", ok: false); return; }
            // A local server at an address off this PC is a cloud brain (the words leave the PC), and gets the cloud rules.
            var tier = BrainCatalog.TierOf(provider, baseUrl);
            if (tier == BrainTier.Cloud && !(_owner.BrainCloudUsable && _owner.BrainsEnabled))
            {
                SetStatus("This address is not on this PC, so it counts as a cloud brain. Turn on “Allow cloud brains” to test it.", ok: false);
                return;
            }
            var key = IsCloud ? BrainKeyVault.Load(provider) : null;
            if (key is null && IsCloud && NeedsKey) { SetStatus($"Save your {name} key first.", ok: false); return; }

            var cts = new CancellationTokenSource(BrainTestTimeout);
            _testCts = cts;
            SetTesting(true);
            SetStatus(Model.Length == 0 ? "Looking for models…" : "Testing…", ok: false);
            try
            {
                IReadOnlyList<string> models = [];
                try
                {
                    models = await Task.Run(() => BrainFactory.ListModelsAsync(provider, baseUrl, key, BrainHttp, cts.Token), cts.Token);
                }
                catch (BrainException ex) when (ex.Failure is not (BrainFailure.Unreachable or BrainFailure.Unauthorized or BrainFailure.Timeout))
                {
                    // Some servers cannot list models; a model that is already chosen can still be tested.
                    if (Model.Length == 0 && BrainCatalog.DefaultModel(provider).Length == 0) throw;
                }
                if (_testCts != cts) return; // the provider changed meanwhile

                FillModels(models);
                var model = PickModel(models);
                if (model.Length == 0) { SetStatus($"No models found in {name} yet. Download one in {name} first.", ok: false); return; }
                if (Model.Length == 0 && models.Count > 0) Model = model; // remember the first pick, so MoonLeap uses the model that was tested

                SetStatus($"Asking {model}…", ok: false);
                var brain = BrainFactory.Create(provider, tier, baseUrl, model, key, BrainHttp, BrainTestTimeout);
                var request = new BrainRequest([new BrainMessage("user", "Reply with the single word OK.")], MaxTokens: 5);
                var reply = await Task.Run(() => brain.CompleteAsync(request, cts.Token), cts.Token);
                if (_testCts != cts) return;
                SetStatus($"Connected · {model} · replied in {reply.Elapsed.TotalMilliseconds:0} ms", ok: true);
            }
            catch (OperationCanceledException)
            {
                if (_testCts == cts) SetStatus($"No reply from {name} within {BrainTestTimeout.TotalSeconds:0} seconds.", ok: false);
            }
            catch (BrainException ex)
            {
                if (_testCts == cts) SetStatus(Describe(ex, provider, baseUrl), ok: false);
            }
            catch (HttpRequestException)
            {
                if (_testCts == cts) SetStatus(Unreachable(provider, baseUrl), ok: false);
            }
            catch (Exception ex)
            {
                if (_testCts == cts) SetStatus("The test failed: " + ex.Message, ok: false);
            }
            finally
            {
                if (_testCts == cts)
                {
                    _testCts = null;
                    SetTesting(false);
                }
                cts.Dispose();
            }
        }

        /// <summary>
        /// Starts the built-in brain with the model in use (up to 90 s for a first load), asks for one word (20 s), and stops the server
        /// again: Settings never leaves one running. MoonLeap itself starts its own when it needs the brain.
        /// </summary>
        private async Task TestBuiltInAsync()
        {
            var model = LocalBrainCatalog.Find(Brains.BuiltInModel);
            if (model is null || !LocalBrainServer.IsInstalled(model)) { SetStatus("Install a model below first.", ok: false); return; }

            var cts = new CancellationTokenSource(LocalBrainServer.StartTimeout + BrainTestTimeout);
            _testCts = cts;
            SetTesting(true);
            SetStatus($"Starting the built-in brain with {model.Title.Split(" (")[0]}…", ok: false);
            var server = new LocalBrainServer(() => TimeSpan.Zero);
            try
            {
                var endpoint = await Task.Run(() => server.EnsureEndpointAsync(model, cts.Token), cts.Token);
                if (_testCts != cts) return;
                SetStatus($"Asking {model.Title.Split(" (")[0]}…", ok: false);
                var brain = BrainFactory.Create(BrainProvider.BuiltIn, BrainTier.Local, endpoint.BaseUrl, endpoint.Model, endpoint.ApiKey, BrainHttp, BrainTestTimeout);
                var request = new BrainRequest([new BrainMessage("user", "Reply with the single word OK.")], MaxTokens: 16, Think: false);
                var reply = await Task.Run(() => brain.CompleteAsync(request, cts.Token), cts.Token);
                if (_testCts != cts) return;
                SetStatus($"Ready · {model.Title.Split(" (")[0]} · replied in {reply.Elapsed.TotalMilliseconds:0} ms" + (endpoint.OnGpu ? "" : " (on the CPU)"), ok: true);
            }
            catch (OperationCanceledException)
            {
                if (_testCts == cts) SetStatus("The built-in brain did not answer in time.", ok: false);
            }
            catch (LocalBrainServerException ex)
            {
                // The first line says what happened; the last is llama-server's own last error, if any.
                var lines = ex.Message.Split('\n');
                if (_testCts == cts) SetStatus(lines.Length > 1 ? lines[0] + " " + lines[^1].Trim() : lines[0], ok: false);
            }
            catch (BrainException ex)
            {
                if (_testCts == cts) SetStatus("The built-in brain started but did not answer: " + ex.Message, ok: false);
            }
            catch (Exception ex)
            {
                if (_testCts == cts) SetStatus("The test failed: " + ex.Message, ok: false);
            }
            finally
            {
                server.Dispose(); // stops the server this test started
                if (_testCts == cts)
                {
                    _testCts = null;
                    SetTesting(false);
                }
                cts.Dispose();
            }
        }

        /// <summary>The chosen model; else, the first time, a Gemma model on a local server, the provider's default, or the first one listed.</summary>
        private string PickModel(IReadOnlyList<string> models)
        {
            if (Model.Length > 0) return Model;
            var fallback = BrainCatalog.DefaultModel(Provider);
            if (!IsCloud && models.FirstOrDefault(m => m.Contains("gemma", StringComparison.OrdinalIgnoreCase)) is { } gemma) return gemma;
            if (fallback.Length > 0 && (models.Count == 0 || models.Contains(fallback, StringComparer.OrdinalIgnoreCase))) return fallback;
            return models.FirstOrDefault(IsChatModel) ?? models.FirstOrDefault() ?? "";
        }

        // Model lists also hold speech, embedding and safety models that cannot chat.
        private static bool IsChatModel(string model) =>
            !new[] { "whisper", "tts", "embed", "guard", "moderation", "dall-e", "image", "audio", "transcribe" }.Any(w => model.Contains(w, StringComparison.OrdinalIgnoreCase));

        private string Describe(BrainException ex, BrainProvider provider, string baseUrl) => ex.Failure switch
        {
            BrainFailure.Unreachable => Unreachable(provider, baseUrl),
            BrainFailure.Unauthorized when IsCloud => $"{ProviderName} did not accept the key. Check it and save it again.",
            BrainFailure.RateLimited => $"{ProviderName} is busy or your limit is used up. Try again in a minute.",
            BrainFailure.Timeout => $"No reply from {ProviderName} within {BrainTestTimeout.TotalSeconds:0} seconds.",
            _ => ex.Message,
        };

        private string Unreachable(BrainProvider provider, string baseUrl) => provider switch
        {
            BrainProvider.Ollama => "Ollama isn't running — start it, or install it from ollama.com",
            BrainProvider.LmStudio => "LM Studio isn't running — open it and start its local server.",
            BrainProvider.LlamaServer => $"No llama.cpp server at {baseUrl} — start llama-server first.",
            BrainProvider.Custom => $"Could not reach {baseUrl}.",
            _ => $"Could not reach {ProviderName}. Check your internet connection.",
        };

        internal void CancelTest()
        {
            if (_testCts is null) return;
            _testCts.Cancel();
            _testCts = null;
            SetTesting(false);
            SetStatus(null, ok: false);
        }

        /// <summary>Starts over after the provider changed or the settings were replaced.</summary>
        internal void Reset()
        {
            CancelTest();
            _addressText = null;
            _addressError = null;
            _keyMessage = null;
            _keyHint = IsCloud ? BrainKeyVault.Hint(Provider) : null;
            FillModels([]);
            SetStatus(null, ok: false);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
