# Optional external tools and artwork

Glary Utilities, WizTree and Revo Uninstaller are not part of Profile Wizard's source or public release artifact. The operator may locate a separately obtained copy and launch it in a separate process. Its behavior and license are controlled by its publisher.

- Glary Utilities: https://www.glarysoft.com/downloads/ — privacy: https://www.glarysoft.com/privacy-policy/
- WizTree: https://diskanalyzer.com/download — license and privacy links are available on that publisher page.
- Revo Uninstaller Free Portable: https://www.revouninstaller.com/

**Chris Titus WinUtil** (Chris Titus Tech's Windows Utility, MIT, Copyright (c) 2022 CT Tech Group LLC, https://github.com/ChrisTitusTech/winutil) is included in release downloads as `Tools\WinUtil\winutil.ps1`: the official release file, unchanged, with its license (`LICENSE.txt`) and a record of its version and SHA-256 (`winutil-source.json`). It is not in this source repository. Profile Wizard runs it as a file in its own PowerShell window and never uses the `irm christitus.com/win | iex` one-liner.

Release downloads carry the Zstd (BSD) command-line engine, with its license and source archive, and the SharpZipLib (MIT) and Microsoft System.* (MIT) libraries, each with its own license file. The public app-only CI build includes none of them. Profile Wizard no longer includes LZ4.

Reliability Monitor (`perfmon /rel`) and the BitLocker check use components built into Windows.

Organizational use and redistribution can require different vendor licenses. Do not add vendor executables, license keys, or archives to this repository or the app-only signing package.

The Profile Wizard computer/profile artwork was generated for this project using OpenAI's image generation tool. Its prompt and icon conversion script are included in assets. The no-image public signing candidate contains no artwork resources. No ForensiT code or executables are included.

Build scripts use Windows/.NET Framework system components and Microsoft SignTool is not currently required. CI uses the official actions/checkout and actions/upload-artifact projects at pinned source commits under their respective upstream licenses; their code is not embedded in Profile Wizard's EXE.
