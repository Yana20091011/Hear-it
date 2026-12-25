# Desktop preview validation

The Windows CI job builds the .NET Framework 4.8 x64 executable, runs shared
navigation and reading-history checks, then drives a separate WPF fixture
through the same UI Automation implementation used by the app. Fixture checks
verify a radio's actual selected state, editable-field handoff, password
exclusion and a button's observable action. Packaging runs only after success.
Pointer checks move the Windows cursor over two fixture options, verify the
option under the cursor is selected and reject stale targets after movement.
The actual reader highlights two fixture controls. Windows mouse input clicks
a radio, double-clicks a file-like list item and drags across an edit box with the highlight visible. The checks inspect
the resulting selected option and text range. The actual desktop executable is also started, paused, resumed and quit through
its panel to catch startup and shutdown failures.

These checks do not establish compatibility with Google Forms, Google Docs,
Google Classroom, Windows Explorer, taskbar, or any particular user's apps.
They also do not test speaker/audio output, low-level physical key delivery,
mixed-DPI highlight placement or sign-in startup on a user's computer.

Before treating this preview as reliable, manually check on Windows:

- Welcome finishes before implicit focus/hover starts reading.
- Pointing reads a label and a supported text line without opening it.
- Normal click/double-click, taskbar, Alt+Tab and Win+Shift+S still work.
- F8 arrows remain within a column while left/right reaches the adjacent area.
- Enter opens a native button, selects a quiz option and hands off an edit box.
- Esc restores arrows and Enter; F9 cancels speech; F10 repeats a completed item.
- Interrupted readings are available again, completed readings stay quiet.
- A real English Windows voice is selected even with Chinese Windows language.
- F6 and the tray menu recover a hidden window, and Quit removes the hook.
- Optional sign-in startup works from its permanent installed folder.
- 100%, 150% and mixed-monitor DPI highlights align with the target.

No live Google account or real user quiz has been tested by CI. Record the app,
version, action and result when reporting a problem.

Voice command parsing, confidence threshold, wake-phrase requirement, output
overlap policy, F7 capture and grammar compilation are checked automatically.
The actual panel must begin with the microphone off. Live microphone recognition,
accents, acoustic feedback and missing-device behavior have NOT been tested
on a user's Windows computer. CI does not enable or record a microphone.

Version 2.4 adds shortcut policy, editable-field discovery (including empty
fields and read-only exclusion), and remembered-window identity checks.
Manually verify fast arrow bursts, F5 followed by Enter and ordinary typing,
F9 during a slow navigation query, and Alt+Tab resuming the expected item.
The browser's F5 refresh is intercepted only in keyboard navigation mode when
F5 is assigned to next field. Choose another key or Disabled in settings.
