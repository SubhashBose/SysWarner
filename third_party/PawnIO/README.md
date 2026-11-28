# PawnIO setup (bundled, unmodified)

`PawnIO_setup.exe` is the official PawnIO installer, unmodified. Its built-in text says:
"This installer can be redistributed unmodified."

| | |
|---|---|
| Source | https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe |
| Version | 2.2.0.0 |
| SHA-256 | `1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032` |
| Signer | `O=namazso, CN=namazso.eu` (GLOBALTRUST 2015 CODESIGNING 1) |
| Switches | `-install`, `-uninstall`, `-silent` (also `-unrestricted`, `-debuginfo`) |
| Installs to | `%ProgramFiles%\PawnIO`, with uninstall entry `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO` |

The build copies it next to `SysWarner.exe`. To update it, replace the file with a newer official
release. SysWarner reads its version and offers an update, and refuses to run any copy that isn't
validly signed by namazso.
