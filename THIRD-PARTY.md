# Optional external tools and artwork

Glary Utilities and WizTree are not part of Profile Wizard's source or public release artifact. The operator may locate a separately obtained copy and launch it in a separate process. Its behavior and license are controlled by its publisher.

- Glary Utilities: https://www.glarysoft.com/downloads/ — privacy: https://www.glarysoft.com/privacy-policy/
- WizTree: https://diskanalyzer.com/download — license and privacy links are available on that publisher page.

Organizational use and redistribution can require different vendor licenses. Do not add vendor executables, license keys, or archives to this repository or the app-only signing package.

The Profile Wizard computer/profile artwork was generated for this project using OpenAI's image generation tool. Its prompt and icon conversion script are included in assets. The no-image public signing candidate contains no artwork resources. No ForensiT code or executables are included.

Build scripts use Windows/.NET Framework system components and Microsoft SignTool is not currently required. CI uses the official actions/checkout and actions/upload-artifact projects at pinned source commits under their respective upstream licenses; their code is not embedded in Profile Wizard's EXE.
