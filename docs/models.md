# Speech models

MoonLeap recognizes speech on your PC with [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and NVIDIA Parakeet models. The models are large (130 to 640 MB), so they are not in the source repository or the release ZIP. MoonLeap stays a few MB, and you install only the model you want, from the app.

## Install and uninstall (Settings → Speech)

Open **Settings → Speech**. Each model has its size and an **Install** or **Uninstall** button.

- **Install** downloads the model, checks it against a pinned SHA-256, unpacks it and moves it into place in one step. A progress bar shows the download, and **Cancel** stops it and leaves nothing behind. A download that does not match its checksum is discarded.
- **Uninstall** removes the model's folder after you confirm. If MoonLeap is using the model at that moment, nothing is removed and you are asked to pause or quit MoonLeap first. If the model was selected, the setting goes back to *Automatic*.
- The first time you hold Ctrl+Win with no model installed, MoonLeap says so in the notch and opens this page.
- A newly installed model is picked up the next time MoonLeap loads its model (the first press after the idle unload), so there is no restart.

Installing needs an internet connection and tar.exe (included with Windows 10 and later). This is the only time MoonLeap uses the network, and only when you press **Install**. Nothing you say is ever uploaded.

## Which model

With the setting **Speech model** on *Automatic*, MoonLeap picks the first installed one in this order (the light model comes first on a PC with under 6 GB of memory):

| Model (folder name) | Download | On disk | RAM while loaded | Notes |
| --- | --- | --- | --- | --- |
| Parakeet Unified 0.6B (`parakeet-unified`) | 478 MB | 633 MB | about 700 MB | Most accurate on quiet, far-from-the-mic speech in our tests. |
| Parakeet TDT 0.6B v2 (`parakeet-v2`) | 460 MB | 631 MB | about 700 MB | English. Good, with a few wrong words on hard audio. |
| Parakeet TDT 0.6B v3 (`parakeet-v3`) | 464 MB | 640 MB | about 700 MB | 25 languages; slightly worse than v2 in English. |
| Parakeet TDT 110M (`parakeet-110m`) | 103 MB | 131 MB | about 190 MB | The low-memory option. Use it only with a close microphone. |

The model loads on your first hotkey press and unloads after the idle time you set, so it takes no memory before that. [`FINDINGS.md`](FINDINGS.md) section 10 has the measurements behind this table.

## Where models are stored

Models installed from Settings go to `%LOCALAPPDATA%\MoonLeap\models\<folder name>`, which any user can write to wherever MoonLeap itself is unpacked. **Open folder** in Settings opens it.

MoonLeap also finds a `models` folder next to `MoonLeap.TrayHost.exe` or in any parent folder (a source checkout, or models you copied in by hand). Those are listed as installed too, and **Uninstall** removes them from where they are.

Each model folder holds `encoder.int8.onnx`, `decoder.int8.onnx`, `joiner.int8.onnx` and `tokens.txt`.

## Where the downloads come from

The Parakeet ONNX exports are published by the sherpa-onnx project on its [`asr-models` release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/asr-models); the weights are NVIDIA's. The catalog (URLs and SHA-256 hashes) is in [`src/MoonLeap.Core/Models/ModelCatalog.cs`](../src/MoonLeap.Core/Models/ModelCatalog.cs):

| Model | Archive |
| --- | --- |
| `parakeet-unified` | `sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming` |
| `parakeet-v2` | `sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8` |
| `parakeet-v3` | `sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8` |
| `parakeet-110m` | `sherpa-onnx-nemo-parakeet_tdt_transducer_110m-en-36000-int8` |

To add a model, add an entry with its size and the SHA-256 GitHub shows for the asset (`gh api repos/k2-fsa/sherpa-onnx/releases/tags/asr-models --jq '.assets[] | [.name, .digest]'`). It needs the same four files and the `nemo_transducer` type that `ParakeetRecognizer` loads.

## Manual install

If you cannot use the in-app download, download one of the archives above, extract it, and put the folder at `%LOCALAPPDATA%\MoonLeap\models\<folder name>`:

```powershell
mkdir "$env:LOCALAPPDATA\MoonLeap\models"
tar -xjf sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2
Move-Item sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8 "$env:LOCALAPPDATA\MoonLeap\models\parakeet-v2"
```

## Licenses

The NVIDIA Parakeet weights are licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) and the sherpa-onnx code under Apache-2.0. NVIDIA does not endorse MoonLeap.
