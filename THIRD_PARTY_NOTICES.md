# Third-party notices

MoonLeap uses the open-source packages listed in the project files (`*.csproj`) under their own licenses. This file lists the open-source projects that MoonLeap's **design** draws on. Ideas, protocols and formats are reimplemented in C#. If any code is ever copied, the copied file says so in its header and the project's license text below applies to it.

| Project | License | What MoonLeap takes |
| --- | --- | --- |
| [Freefall](https://github.com/walidboulanouar/freefall) | MIT, Copyright (c) 2026 Freefall contributors | A planner grammar with one command per line, each line run as soon as it is complete; bounded decision questions that fail closed; safety-gate rules (Esc twice stops, confirm sends/deletes/purchases/credentials); Dry-run / Drive / Background modes; instant commands; the latency clock report. |
| [OpenJarvis](https://github.com/open-jarvis/OpenJarvis) | Apache License 2.0 | The `SKILL.md` skill format (agentskills.io style); discovering skills from repeated traces; tracking latency, energy and cost as metrics. |
| [Clicky](https://github.com/farzaa/clicky) | MIT, Copyright (c) 2026 Farza | The flight math for a companion cursor that points at things (bezier arc, smoothstep easing, a duration set by distance) and the point-tag idea. MoonLeap's moon artwork is original. |
| [browser-use](https://github.com/browser-use/browser-use) | MIT | The idea of reporting one outcome line per action ("screen changed" / "no visible change"). Reimplemented; no code copied. |
| [UFO](https://github.com/microsoft/UFO) | MIT | Listing open dialogs and menus first in the screen table. Reimplemented; no code copied. |

The full MIT and Apache 2.0 license texts are at <https://opensource.org/license/mit> and <https://www.apache.org/licenses/LICENSE-2.0>.
