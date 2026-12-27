# SMTC Bridge (original Python version)

nutty's original Python version, kept for reference and for comparing its output with the C# port. The C# port in `src\SMTCBridge` replaces it.

- Start it with `launch.bat`, or from the repository root so it finds `smtc-bridge.ico`: `python python\smtc-bridge.pyw`. It reads `python\settings.ini`.
- `build.bat` builds `python\dist\SMTC-Bridge.exe` with PyInstaller.
- To run it next to the C# version, give one of them another port in its `settings.ini`.
- nutty's own README is in [ORIGINAL-README.md](ORIGINAL-README.md).
