# EchoLen Desktop 2.4.0 preview

Windows 10/11 x64 accessibility reader. Targets .NET Framework 4.8; uses WPF,
Windows UI Automation and System.Speech, without external NuGet dependencies.
Build on Windows with Visual Studio/MSBuild or .NET SDK and the 4.8 targeting pack:

```powershell
dotnet build windows/EchoLen.Tests/EchoLen.Tests.csproj -c Release
windows/EchoLen.Tests/bin/Release/net48/EchoLen.Tests.exe
```

See QUICK-START.txt for controls and TESTING.md for verification boundaries.
Accessibility queries run on a separate MTA worker with bounded admission.
Keyboard hooks enqueue work and never call UI Automation. Mouse input is not
intercepted. Speech uses a separate STA dispatcher. The transparent highlight
does not activate or take mouse input. Start at sign-in changes only the
current user's Run entry when the checkbox is explicitly changed.

The preview is a standalone reader. It does not coordinate with the browser
extension yet; use one reader at a time. AI voice APIs, sentence
stepping and customizable desktop function keys are not included in 2.1.

Voice navigation uses a separate opt-in System.Speech recognition engine. Only
fixed English wake phrases are loaded. Microphone audio is not uploaded or
stored. Output-overlap and confidence checks reject navigation/action commands
during TTS, leaving only stop available. See QUICK-START.txt for setup.

### 2.4 navigation efficiency
Rapid arrow presses cancel speech and defer reading until the final item settles.
F5 (customizable in F6 settings) selects the next visible editable field; Enter
hands off for typing. Window-level selection memory is bounded, session-only,
and restored only after a fresh matching snapshot. Browser tabs sharing a window
do not receive separate history. First launch gives the full welcome; later
launches use a short prompt.
