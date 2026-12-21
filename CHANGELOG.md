# Changelog

All notable changes to **Windows Visibility Research Lab** are documented in this file.

## [v1.3.0] - 2026-12-22

### Added
- **Full-Black Practice UI (`#000000`):** Redesigned the floating AI overlay with `#000000` / `#080808` / `#101010` / `#171717` panels, `#252525` borders, quick practice prompt chips (`Explain question`, `Find error`, `Review code`, `Suggest solution`), and dark-themed `ScrollBar`, `ToggleButton`, `ToolTip`, and `ComboBox` templates.
- **Layered Text Capture (`TextCaptureService`):**
  - Layer 1: Chromium DOM extraction via CDP (`--remote-debugging-port=9222`) including Monaco/CodeMirror/textarea editor detection.
  - Layer 2: UI Automation with filtering for browser shell noise (e.g., `"Chrome Legacy Window"`) and title-only detection.
  - Layer 3: Windows OCR (`Windows.Media.Ocr.OcrEngine`) fallback on the active window or selected region.
  - Expandable **Capture Diagnostics** panel and one-click **OCR Region Fallback** banner.
- **Targeted Screenshot Capture:**
  - **Selected Region (`RegionSelectionWindow`):** Multi-monitor, DPI-aware rectangle selection overlay (primary mode).
  - **Active Window** and **Active Browser Content** capture modes.
  - Preview card with **Crop Again**, **OCR Text**, and **Remove** actions, plus multimodal capability checks.
- **Global & Window Shortcuts (`GlobalShortcutManager`):** `Ctrl+Alt+Space` (Show/Hide), `Ctrl+Shift+E` (visible Compact Mode), `Ctrl+Shift+C` (Capture Text), `Ctrl+Shift+S` (Capture Screenshot), `Ctrl+Shift+Z` (Clear Context), `Ctrl+Enter` (Send), `Ctrl+N` (New Conversation), `Esc` (context-aware stop/collapse), `Ctrl+Q` (Confirm & Exit).

## [v1.2.0] - 2026-12-22

### Added
- Promoted `OverlayWindow` to the primary application startup experience with full streaming chat UI, Markdown code blocks with Copy Code, and `ProviderSettingsWindow`.
- Implemented `ILLMProvider` and `ChatEngine` for **OpenRouter**, **NVIDIA NIM**, **Groq**, and **Google Gemini** with SSE streaming, model catalog refresh, DPAPI `CurrentUser` secret storage, and ephemeral mode.

## [v1.1.0] - 2026-12-22

### Fixed
- Custom `ComboBox` and `ComboBoxItem` control templates in `DarkTheme.xaml` to eliminate white Aero dropdown backgrounds.

## [v1.0.0] - 2026-12-22

### Added
- Initial release of Windows Visibility Research Lab (Core, Windows, Infrastructure, Experiments, App) with 10-page Research Dashboard, `SetWindowDisplayAffinity` experiments, `RegisterHotKey` vs `RawInput` backends, read-only Process Metadata inspection, `.NET` Packaging Lab, Security Observability, and automated xUnit test suites.
