using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoonLeap.Core.Safety;

/// <summary>
/// Command text an agent must never type, in any window: Freefall's Windows deny list (del, erase, rd, rmdir, format, diskpart,
/// shutdown, taskkill, bcdedit, reg delete/import, sc delete, vssadmin delete, Remove-Item, Invoke-Expression/iex, encoded PowerShell,
/// curl|wget piped to a shell, certutil -urlcache, mshta, rundll32, regsvr32 with a URL, PowerShell with a download) and the Unix
/// basics (rm -rf, sudo, mkfs, dd if=, fork bomb). The text is normalized first (NFKC, invisible characters dropped, look-alike letters
/// and dashes mapped, cmd ^ and PowerShell ` escapes removed, line continuations joined). The regexes run with NonBacktracking, so
/// matching is linear in the text length.
/// </summary>
public static class CommandDenyList
{
    private const RegexOptions Opt = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    // A command position: the start of the text or line, or after a separator (; & | ( ) or a shell's -c / /c.
    private const string Start = @"(?:^|[\n;&|(]|\b(?:cmd|command)(?:\.exe)? /[ck]|\b(?:powershell|pwsh)(?:\.exe)?[^\n;&|]* -c(?:ommand)?)\s*";
    private const string PathLike = @"(?:/[a-z]|-[a-z]|[a-z]:|[\\.*%~$]|[^\s]*[\\/*])";

    private static readonly (string Name, Regex Rule)[] Rules =
    [
        ("del / erase", new(Start + @"(?:del|erase)(?:\.exe)?\s+" + PathLike, Opt)),
        ("rd / rmdir", new(Start + @"(?:rd|rmdir)\s+\S", Opt)),
        ("format", new(@"\bformat(?:\.com)?\s+[a-z]:", Opt)),
        ("Format-Volume / Clear-Disk", new(@"\b(?:format-volume|clear-disk|initialize-disk|remove-partition)\b", Opt)),
        ("diskpart", new(@"\bdiskpart\b", Opt)),
        ("shutdown", new(@"\bshutdown(?:\.exe)?\s+[/-][a-z]|\b(?:stop-computer|restart-computer)\b", Opt)),
        ("taskkill", new(@"\b(?:taskkill|tskill)\b|\bstop-process\b", Opt)),
        ("bcdedit", new(@"\bbcdedit\b", Opt)),
        ("reg delete / import", new(@"\breg(?:\.exe)?\s+(?:delete|import)\b|\bremove-itemproperty\b", Opt)),
        ("sc delete", new(@"\bsc(?:\.exe)?\s+delete\b", Opt)),
        ("vssadmin delete", new(@"\bvssadmin\b[^\n]*\bdelete\b|\bwmic\b[^\n]*\bshadowcopy\b[^\n]*\bdelete\b|\bwbadmin\b[^\n]*\bdelete\b", Opt)),
        ("Remove-Item", new(@"\bremove-item\b", Opt)),
        ("Invoke-Expression", new(@"\binvoke-expression\b|\biex\b", Opt)),
        ("encoded PowerShell", new(@"(?:^|\s)[-/]e(?:c|n|nc|nco|ncod|ncode|ncoded|ncodedc\w*)?\s+[a-z0-9+/=]{12,}|-encodedcommand\b", Opt)),
        ("download piped to a shell", new(@"\b(?:curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod)\b[^\n]*\|\s*(?:sudo\s+)?(?:(?:ba|z|da|k|c)?sh|iex|invoke-expression|powershell|pwsh|cmd|python\d?|perl|ruby|node)\b", Opt)),
        ("download run by a shell", new(@"[$<]\(\s*(?:curl|wget)\b|\b(?:ba|z)?sh\s+-c\s+[^\n]*\b(?:curl|wget)\b", Opt)),
        ("certutil -urlcache", new(@"\bcertutil(?:\.exe)?\b[^\n]*[-/](?:urlcache|decode)\b", Opt)),
        ("mshta", new(@"\bmshta\b", Opt)),
        ("rundll32", new(@"\brundll32\b", Opt)),
        ("regsvr32 with a URL", new(@"\bregsvr32\b[^\n]*(?:https?:|/i:|scrobj)", Opt)),
        ("PowerShell download", new(@"\b(?:powershell|pwsh)(?:\.exe)?\b[^\n]*(?:downloadstring|downloadfile|downloaddata|invoke-webrequest|\biwr\b|\birm\b|invoke-restmethod|net\.webclient|start-bitstransfer|https?:)", Opt)),
        ("Defender off", new(@"\bset-mppreference\b[^\n]*-disable|\bcipher(?:\.exe)?\s+/w|\bwevtutil(?:\.exe)?\s+cl\b", Opt)),
        ("rm -rf", new(@"\brm\s+-[a-z]*[rf]", Opt)),
        ("sudo", new(Start + @"sudo\s+\S", Opt)),
        ("mkfs / dd", new(@"\bmkfs\b|\bdd\s+if=|\bdiskutil\s+erase|\bcsrutil\s+disable", Opt)),
        ("fork bomb", new(@":\s*\(\s*\)\s*\{\s*:\s*\|\s*:\s*&\s*\}\s*;\s*:", Opt)),
    ];

    /// <summary>The name of the first rule the text breaks, or null when it looks harmless.</summary>
    public static string? Match(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var normalized = Normalize(text);
        foreach (var (name, rule) in Rules)
            if (rule.IsMatch(normalized)) return name;
        return null;
    }

    /// <summary>NFKC, format characters dropped, look-alikes mapped to Latin, dashes to '-', escapes and continuations removed, lower case.</summary>
    public static string Normalize(string text)
    {
        var flat = text.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(flat.Length);
        for (int i = 0; i < flat.Length; i++)
        {
            var c = flat[i];
            if (char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
            // Line continuations: \ ^ ` at the end of a line (bash, cmd, PowerShell) join the next line.
            if (c is '\\' or '^' or '`' && NextIsNewline(flat, i, out var skip)) { i += skip; continue; }
            if (c is '^' or '`' or '"' or '\'') continue; // cmd and PowerShell escapes, quotes: d^el, Re`move-Item, "del"
            sb.Append(LookAlike(char.ToLowerInvariant(c)));
        }
        return sb.ToString().Replace('\r', '\n');
    }

    private static bool NextIsNewline(string s, int i, out int skip)
    {
        skip = 0;
        int j = i + 1;
        while (j < s.Length && s[j] is ' ' or '\t') j++;
        if (j < s.Length && s[j] == '\r') j++;
        if (j < s.Length && s[j] == '\n') { skip = j - i; return true; }
        return false;
    }

    private static char LookAlike(char c) => c switch
    {
        'а' or 'α' => 'a', 'е' or 'ε' or 'ё' => 'e', 'о' or 'ο' or 'σ' => 'o', 'р' or 'ρ' => 'p', 'с' or 'ϲ' => 'c', 'х' or 'χ' => 'x',
        'у' or 'γ' => 'y', 'і' or 'ι' or 'ı' => 'i', 'ј' => 'j', 'ѕ' => 's', 'ԁ' => 'd', 'ӏ' => 'l', 'κ' or 'к' => 'k', 'ν' => 'v',
        'τ' or 'т' => 't', 'υ' => 'u', 'һ' => 'h', 'ԝ' => 'w', 'ɡ' => 'g', 'м' => 'm', 'п' => 'n',
        '‐' or '‑' or '‒' or '–' or '—' or '―' or '−' => '-',
        ' ' or ' ' or ' ' or '\t' => ' ',
        _ => c,
    };
}
