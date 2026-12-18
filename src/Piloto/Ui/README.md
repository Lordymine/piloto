# Ui — theme, fonts and hand-drawn controls of the Piloto design

Namespace `Piloto.Ui`.

## What it does
Holds the app's look: the token table (dark and light theme colours, radii and spacing), the three shipped fonts
and the hand-painted controls the settings window and the capsule use (pill buttons, switch, drop-down list,
option cards, side menu, slider, meter, shortcut keys, labels without padding). It also has the settings window's layout
panels, all measured in 96-dpi units and scaled by the window's DPI (PerMonitorV2).
Only appearance lives here: no behaviour depends on these values.

## Depends on
- `Bar/BarStyle` — the effective theme (`BarStyle.T` with the `Tokens`, `Dark`, `SystemTheme()`), `Rounded`, `IconButton.FocusRing`
  and `ReduceMotion`
- `Infrastructure/DiagnosticLog` — logs a font that is missing or not registered with GDI (`Fonts`)

## Used by
- `Settings/*` (`SettingsWindow`, `SettingsSection` and the sections) — build the pages with `SettingsPage`, `SectionHeader`,
  `SettingsCard`, `SettingsRow`, `CardGrid`, `StatusCard`, `LabeledSlider` and the controls; `SettingsWindow` walks the
  controls and calls `IThemed.Retheme` on every theme change
- `Bar/*` (`BarStyle`, `CapsuleBar`, `CapsuleCanvas`, `BarStatus`, `SuggestionStrip`, `MarkdownView`, `PlanView`…) —
  `Tokens`, `Fonts`, `PillButton` and labels in the capsule
- `Actions/*` (`ReviewPanel`, `Annotation`, `LabelLayout`) and `Connection/CloudKeyDialog` — fonts, tokens and buttons

## Files
| File | What it has |
|---|---|
| `Theme.cs` | `Tokens` (record with every colour; `Dark`, `Light`, radii, spacing) and the WCAG math `Luminance`/`Contrast`/`Over` |
| `Fonts.cs` | `Fonts`: shipped Inter, Space Grotesk and JetBrains Mono (GDI+ and GDI), system fallbacks, `Body`/`Title`/`Mono` |
| `ThemedPanel.cs` | `IThemed` (receives the theme) and `ThemedPanel`, the abstract base of the layout panels (theme, `Px`, fonts per DPI, surface) |
| `SettingsPage.cs` | `SettingsPage` (a section's page, `FlowLayoutPanel`), `SectionHeader` (title, description, action) and `LabelText.With` |
| `SettingsCards.cs` | `SettingsCard` (card with rows and dividers), `CardGrid` (cards in equal columns) and `StatusCard` (permission) |
| `SettingsRow.cs` | `SettingsRow` (label and hints on the left, controls on the right or below, text box frames) and `LabeledSlider` |
| `Choices.cs` | `OptionCard` (radio card) and `Segmented` (options in one pill) |
| `NavItem.cs` | `NavItem` (item of the settings side menu: dot, name, hint) |
| `Measures.cs` | `KeyCap` (shortcut as keys), `Meter` (microphone level) and `Slider` |
| `PillButton.cs` | `PillKind` (Accent, Outline, Amber, Ghost, Chip) and `PillButton`, the design's text button |
| `ToggleSwitch.cs` | `ToggleSwitch`: an animated switch that is still a `CheckBox` |
| `Dropdown.cs` | `Dropdown`: a DropDownList `ComboBox` painted like the design's `<select>` |
| `PlainLabel.cs` | `PlainLabel` (one line, no GDI padding) and `TextBlock` (wrapping text, measured with the painting flags) |

## Layout panel hierarchy
```
Panel + IThemed
└── ThemedPanel (abstract, ThemedPanel.cs)   derived class implements OnRetheme; may override UpdateFonts and LayoutWhenShown
    ├── SectionHeader   (SettingsPage.cs)
    ├── CardGrid        (SettingsCards.cs)
    ├── StatusCard      (SettingsCards.cs)
    ├── SettingsRow     (SettingsRow.cs)
    └── LabeledSlider   (SettingsRow.cs)

FlowLayoutPanel + IThemed (cannot inherit from Panel; use ThemedPanel.Px and ThemedPanel.PaintSurface)
├── SettingsPage  (SettingsPage.cs)  ← Settings/SettingsSection (abstract) and the sections derive from it
└── SettingsCard  (SettingsCards.cs)
```
The controls (`PillButton`, `ToggleSwitch`, `Dropdown`, `OptionCard`, `Segmented`, `NavItem`, `KeyCap`, `Meter`, `Slider`)
do not implement `IThemed`: they have a `Theme` property (in `ToggleSwitch` it is a field) that the owner (the section, the window or a panel such as `LabeledSlider`) assigns on every theme change.

## Things to watch
- Units: everything that comes from the design is in CSS px at 96 dpi; convert with `Px` (`ThemedPanel.Px(n, dpi)` or each
  control's local `Px`) before using it as a device pixel. `Fonts.Body/Title/Mono` take device pixels.
- `Fonts.Body/Title/Mono` and `PillButton.TextFont` create a new `Font` on every call: use `using` when painting and measuring.
- The theme changes at run time (the "theme" preference and `AppsUseLightTheme`): every new control must receive the theme
  and repaint; a new panel must derive from `ThemedPanel` or implement `IThemed`.
- Contrast: the tokens of **both themes** (`Tokens.Dark` and `Tokens.Light`) have text at 4.5:1 or more on every surface;
  the theme tests (`tests/Piloto.Tests/ThemeTokenTests.cs`) check both themes, pair by pair
  (text, secondary and tertiary on each surface, text on accent and amber, selected cards, lightness
  order). When you change a colour, run `dotnet test`; on screen, `--ui-audit` measures the real contrast in both themes.
- There is no bar colour outside `Tokens` to change along with it: `BarStyle` only reads the table (`BarStyle.T`). What stays outside are
  opacities applied to token colours (pulse and highlights in `Bar/CapsuleCanvas.cs` and `Bar/BarStyle.cs`) and two
  recognition colours in `Bar/BarStyle.Theme.cs` (`NoteGray`, `Color.Firebrick`), which are never painted.
- The controls keep the WinForms base class (`CheckBox`, `ComboBox`, `RadioButton`, `Button`) because the settings
  code and the tests depend on `Checked`, `SelectedIndex`, `Name` and the default accessibility.
- `Display` (in `Segmented` and `Slider`) changes the value without raising an event: use it when hydrating the saved settings.
