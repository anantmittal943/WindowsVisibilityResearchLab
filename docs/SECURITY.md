# Security & Ethical Boundaries

`WindowsVisibilityResearchLab` is strictly a **legitimate Windows internals and visibility research application**:

1. **Authentic Identity**:
   - Runs as `WindowsVisibilityResearchLab.exe` from `%LOCALAPPDATA%\WindowsVisibilityResearchLab`.
   - Never masquerades as `RuntimeBroker.exe` or any Microsoft system binary, never deploys to `C:\Windows\`, and never alters PEB metadata.
2. **No Defense Evasion**:
   - Never adds Windows Defender exclusions (`Add-MpPreference`), never modifies process DACLs to block inspection, and never registers covert persistence.
3. **Controlled Scope**:
   - `SetWindowDisplayAffinity` and window-style experiments operate exclusively on sample windows owned by this application.
   - Raw Input (`WM_INPUT`) is strictly limited to matching explicitly configured research shortcut gestures and never records keystrokes or credentials.
4. **Credential Hygiene**:
   - Secrets entered in the DPAPI Lab are encrypted with `DataProtectionScope.CurrentUser` (or kept in ephemeral memory), zeroed from intermediate byte buffers, and never written to logs or Git.
5. **Capture Exclusion Limitation**:
   - `WDA_EXCLUDEFROMCAPTURE` is a compositor-level hint, **not** a security boundary. It does not prevent physical photography, external HDMI capture, or privileged driver/kernel-level capture.
