# Speech models

Daxon recognizes speech on your PC with [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and NVIDIA Parakeet models. The models are large (130 to 640 MB) and are not part of the source repository or the release ZIP. Daxon stays a few MB; you add only the model you want. No audio ever leaves the PC.

> [!NOTE]
> **Planned:** the Settings app will list every model with an **Install** or **Uninstall** button, so nobody has to fetch files by hand. Until that ships, install a model manually as described below.

## Where Daxon looks

Daxon looks for a folder named `models/<name>` in the folder of `Daxon.TrayHost.exe` and then in every parent folder. So either of these works:

- a release ZIP, extracted: put `models/` next to `Daxon.TrayHost.exe`
- a source checkout: put `models/` at the repository root (it is git-ignored)

Each model folder holds the int8 files `encoder.int8.onnx`, `decoder.int8.onnx`, `joiner.int8.onnx` and `tokens.txt`.

## Which model

With the setting **Speech → Model** on *Automatic*, Daxon picks the first one it finds, in this order:

| Folder name | Size | RAM while loaded | Notes |
| --- | --- | --- | --- |
| `parakeet-unified` | about 630 MB | about 700 MB | Most accurate on quiet, far-from-the-mic speech in our tests. |
| `parakeet-v2` | about 630 MB | about 700 MB | English. Good, with a few wrong words on hard audio. |
| `parakeet-v3` | about 640 MB | about 700 MB | 25 languages; slightly worse than v2 in English. |
| `parakeet-110m` | about 130 MB | about 190 MB | The low-memory option. Use it only with a close microphone. |

The model loads on your first hotkey press and unloads after the idle time you set, so it takes no memory before that. [`FINDINGS.md`](FINDINGS.md) section 10 has the measurements behind this table.

## Getting a model (manual, until Settings can do it)

The Parakeet ONNX exports come from the sherpa-onnx project and the weights from NVIDIA (CC BY 4.0). Pick the int8 package for the model you want from the [sherpa-onnx ASR models release](https://github.com/k2-fsa/sherpa-onnx/releases/tag/asr-models), for example `sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8` or `sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8`, then:

```powershell
# from the folder that should contain models/
mkdir models
tar -xjf sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2
Rename-Item sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8 models\parakeet-v2
```

The folder name decides what Settings shows, so use the names in the table above. Check the result by running `Daxon.TrayHost` and holding Ctrl+Win.

> [!NOTE]
> The v2 and v3 packages are the ones named above. The download sources of `parakeet-unified` and `parakeet-110m` are not recorded in this repository yet; add them here once confirmed. Until then, v2 or v3 is the safe choice.

## Licenses

The NVIDIA Parakeet weights are licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) and the sherpa-onnx code under Apache-2.0. Keep the `README.md` that comes in each package. NVIDIA does not endorse Daxon.
