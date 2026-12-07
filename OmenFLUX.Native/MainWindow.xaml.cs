using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using OmenFLUX.Dialogs;
using OmenFLUX.Effects;
using OmenFLUX.Hardware;
using OmenFLUX.Models;
using OmenFLUX.Services;

namespace OmenFLUX
{
    public partial class MainWindow : Window
    {
        private readonly SharedMemoryLighting _shm;
        private readonly OlsHandoverManager _handover;
        private readonly AnimationEngine _engine;
        private readonly ProfileManager _profiles;
        private readonly StateManager _state;
        private readonly TrayService _tray;
        private readonly Action _onQuitRequested;

        private readonly Dictionary<EffectType, Border> _effectCards = new();
        private readonly Dictionary<string, Border> _profileCards = new(StringComparer.OrdinalIgnoreCase);

        private HashSet<int> _selectedZones = new() { 0, 1, 2, 3 };
        private RgbColor[] _currentZoneColors;
        private string _activeProfileName = string.Empty;
        private bool _suppressUiEvents;
        private bool _allowRealClose;

        // Throttled live preview state from AnimationEngine (30 FPS -> UI thread safely)
        private volatile RgbColor[]? _pendingFrameColors;
        private readonly DispatcherTimer _uiSyncTimer;

        // Reusable brushes for Cyber-Stealth states
        private static readonly Brush InactiveToggleBg = Brushes.Transparent;
        private static readonly Brush InactiveToggleBorder = Brushes.Transparent;
        private static readonly Brush InactivePillBg = new SolidColorBrush(Color.FromArgb(0xD9, 0x16, 0x1C, 0x2C));
        private static readonly Brush InactivePillBorder = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        private static readonly Brush ActiveCyanGradient = CreateDiagGradient("#3800E5FF", "#2E9D00FF");
        private static readonly Brush ActiveOlsGradient = CreateDiagGradient("#47008CFF", "#3300D2FF");
        private static readonly Brush ActiveAutostartGradient = CreateDiagGradient("#3800E676", "#2E00E5FF");
        private static readonly Brush CardNormalBg = new SolidColorBrush(Color.FromArgb(0xCC, 0x12, 0x16, 0x22));
        private static readonly Brush CardHoverBg = new SolidColorBrush(Color.FromArgb(0xF2, 0x18, 0x1E, 0x30));
        private static readonly Brush CardActiveBg = new SolidColorBrush(Color.FromArgb(0x24, 0x00, 0xE5, 0xFF));
        private static readonly Brush CardBorderNormal = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
        private static readonly Brush CardBorderHover = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        private static readonly Brush CyanBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF));
        private static readonly Brush SecondaryTextBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0x96, 0xAB));

        public MainWindow(
            SharedMemoryLighting shm,
            OlsHandoverManager handover,
            AnimationEngine engine,
            ProfileManager profiles,
            StateManager state,
            TrayService tray,
            Action onQuitRequested)
        {
            InitializeComponent();

            _shm = shm;
            _handover = handover;
            _engine = engine;
            _profiles = profiles;
            _state = state;
            _tray = tray;
            _onQuitRequested = onQuitRequested;

            _currentZoneColors = _engine.GetZoneColors();
            _activeProfileName = _state.State.ActiveProfile ?? string.Empty;

            // Wire custom native controls
            KeyboardWidget.ZoneSelected += zone => SelectSingleZone(zone);
            KeyboardWidget.KeyTriggered += zone => _engine.TriggerKeyPress(zone);
            ColorWheel.ColorChanged += OnColorWheelChanged;

            // Populate dynamic grids
            BuildHarmonicPaletteChips();
            BuildEffectsDeck();
            BuildProfilesVault();

            // Subscribe to backend events
            _engine.FrameRendered += colors => _pendingFrameColors = colors;
            _handover.StateChanged += _ => Dispatcher.BeginInvoke(UpdateHandoverDisplay);

            // 30 FPS UI frame pump (only paints while window is visible!)
            _uiSyncTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _uiSyncTimer.Tick += UiSyncTimer_Tick;
            _uiSyncTimer.Start();

            SourceInitialized += (_, _) => ApplyDarkTitleBar();
            SyncUiFromServices();
        }

        public void AllowRealClose() => _allowRealClose = true;

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_allowRealClose)
            {
                // Minimize/Hide cleanly to system tray so RGB effects continue uninterrupted
                e.Cancel = true;
                Hide();
                return;
            }
            _uiSyncTimer.Stop();
            base.OnClosing(e);
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = 1;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch { }
        }

        private void UiSyncTimer_Tick(object? sender, EventArgs e)
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;

            RgbColor[]? frame = _pendingFrameColors;
            if (frame != null)
            {
                _pendingFrameColors = null;
                KeyboardWidget.UpdateLighting(frame);
            }
        }

        public void SyncUiFromServices()
        {
            _suppressUiEvents = true;
            try
            {
                _currentZoneColors = _engine.GetZoneColors();
                _activeProfileName = _state.State.ActiveProfile ?? string.Empty;

                SliderSpeed.Value = Math.Clamp(_engine.Speed, SliderSpeed.Minimum, SliderSpeed.Maximum);
                ValSpeed.Text = $"{_engine.Speed:0.0}x";

                SliderBrightness.Value = Math.Clamp(_engine.Brightness, 0.0, 1.0);
                ValBrightness.Text = $"{(int)Math.Round(_engine.Brightness * 100)}%";

                UpdateHandoverDisplay();
                UpdateAutostartDisplay(_state.IsAutostartRegistered());
                UpdateZonePillStyles();
                UpdateZoneSwatches(_currentZoneColors);
                UpdateEffectSelectionVisual(_engine.Effect);
                UpdateProfileSelectionVisual(_activeProfileName);

                int refZone = _selectedZones.Count == 1 ? _selectedZones.First() : 0;
                RgbColor refColor = _currentZoneColors[refZone];
                ColorWheel.SetColorRgb(refColor);
                UpdateHexAndRgbReadout(refColor);

                KeyboardWidget.SetSelectedZones(_selectedZones);
                KeyboardWidget.UpdateLighting(_engine.GetLatestRenderedColors());
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        // =====================================================================
        // HEADER: HANDOVER, AUTOSTART, BACKGROUND, EXIT
        // =====================================================================

        private void UpdateHandoverDisplay()
        {
            ControlOwner owner = _handover.CurrentOwner;
            int? olsPid = _handover.GetOlsPid();
            bool inControl = owner.IsOmenFluxControlled();

            if (inControl)
            {
                BtnTakeControl.Background = ActiveCyanGradient;
                BtnTakeControl.BorderBrush = CyanBrush;
                BtnTakeControl.BorderThickness = new Thickness(1);
                DotTakeControl.Fill = CyanBrush;
                TxtTakeControl.Foreground = Brushes.White;
                BadgeTakeActive.Visibility = Visibility.Visible;

                BtnReleaseOls.Background = InactiveToggleBg;
                BtnReleaseOls.BorderBrush = InactiveToggleBorder;
                BtnReleaseOls.BorderThickness = new Thickness(1);
                DotReleaseOls.Fill = new SolidColorBrush(Color.FromRgb(0x56, 0x5D, 0x70));
                TxtReleaseOls.Foreground = new SolidColorBrush(Color.FromRgb(0x7D, 0x87, 0x9E));
                BadgeReleaseActive.Visibility = Visibility.Collapsed;

                BadgeOlsStatus.Text = olsPid.HasValue ? $"OLS Suspended (PID {olsPid.Value})" : "OLS Suspended";
                TelemetryDot.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00));
                TelemetryDotGlow.Color = Color.FromRgb(0xFF, 0xB3, 0x00);
            }
            else
            {
                BtnTakeControl.Background = InactiveToggleBg;
                BtnTakeControl.BorderBrush = InactiveToggleBorder;
                BtnTakeControl.BorderThickness = new Thickness(1);
                DotTakeControl.Fill = new SolidColorBrush(Color.FromRgb(0x56, 0x5D, 0x70));
                TxtTakeControl.Foreground = new SolidColorBrush(Color.FromRgb(0x7D, 0x87, 0x9E));
                BadgeTakeActive.Visibility = Visibility.Collapsed;

                BtnReleaseOls.Background = ActiveOlsGradient;
                BtnReleaseOls.BorderBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x99, 0xFF));
                BtnReleaseOls.BorderThickness = new Thickness(1);
                DotReleaseOls.Fill = new SolidColorBrush(Color.FromRgb(0x00, 0xB0, 0xFF));
                TxtReleaseOls.Foreground = Brushes.White;
                BadgeReleaseActive.Visibility = Visibility.Visible;

                BadgeOlsStatus.Text = olsPid.HasValue ? $"OLS Active (PID {olsPid.Value})" : "OLS Active";
                TelemetryDot.Fill = new SolidColorBrush(Color.FromRgb(0x00, 0xE6, 0x76));
                TelemetryDotGlow.Color = Color.FromRgb(0x00, 0xE6, 0x76);
            }
        }

        private void EnsureOmenFluxControl()
        {
            if (!_handover.CurrentOwner.IsOmenFluxControlled())
            {
                _handover.TakeControl();
                _engine.Resume();
                _state.State.Owner = "OmenFLUX";
                UpdateHandoverDisplay();
            }
        }

        private void BtnTakeControl_Click(object sender, RoutedEventArgs e)
        {
            _handover.TakeControl();
            _engine.Resume();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();
            UpdateHandoverDisplay();
        }

        private void BtnReleaseOls_Click(object sender, RoutedEventArgs e)
        {
            _engine.Pause();
            _handover.HandoverToOls();
            _state.State.Owner = "OMEN Light Studio";
            _state.SaveState();
            UpdateHandoverDisplay();
        }

        private void BtnToggleAutostart_Click(object sender, RoutedEventArgs e)
        {
            bool next = !_state.IsAutostartRegistered();
            _state.SetAutostart(next);
            UpdateAutostartDisplay(_state.IsAutostartRegistered());
        }

        private void UpdateAutostartDisplay(bool enabled)
        {
            if (enabled)
            {
                BtnToggleAutostart.Background = ActiveAutostartGradient;
                BtnToggleAutostart.BorderBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xE6, 0x76));
                LabelAutostart.Text = "🚀 STARTUP: ON";
                LabelAutostart.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xE6, 0x76));
            }
            else
            {
                BtnToggleAutostart.Background = InactivePillBg;
                BtnToggleAutostart.BorderBrush = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
                LabelAutostart.Text = "💤 STARTUP: OFF";
                LabelAutostart.Foreground = SecondaryTextBrush;
            }
        }

        private void BtnRunBackground_Click(object sender, RoutedEventArgs e) => Hide();

        private void BtnExitApp_Click(object sender, RoutedEventArgs e)
        {
            if (CyberDialog.Confirm(
                    this,
                    "EXIT OMENFLUX",
                    "Quit OmenFLUX and hand keyboard lighting control back to OMEN Light Studio?",
                    confirmText: "QUIT & HANDOVER",
                    isDanger: true))
            {
                _onQuitRequested();
            }
        }

        // =====================================================================
        // ZONE SELECTION & LIVE SWATCHES
        // =====================================================================

        private void ZonePill_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag) return;
            if (tag == "all")
            {
                SelectAllZones();
            }
            else if (int.TryParse(tag, out int z))
            {
                SelectSingleZone(z);
            }
        }

        private void ZoneSwatch_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border b && b.Tag is string tag && int.TryParse(tag, out int z))
            {
                SelectSingleZone(z);
            }
        }

        private void SelectAllZones()
        {
            _selectedZones = new HashSet<int> { 0, 1, 2, 3 };
            KeyboardWidget.SetSelectedZones(_selectedZones);
            UpdateZonePillStyles();
        }

        private void SelectSingleZone(int zone)
        {
            if (zone < 0 || zone >= 4) return;
            _selectedZones = new HashSet<int> { zone };
            KeyboardWidget.SetSelectedZones(_selectedZones);
            UpdateZonePillStyles();

            RgbColor c = _currentZoneColors[zone];
            _suppressUiEvents = true;
            try
            {
                ColorWheel.SetColorRgb(c);
                UpdateHexAndRgbReadout(c);
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void UpdateZonePillStyles()
        {
            bool allSelected = _selectedZones.Count == 4;
            ApplyZonePillVisual(PillZoneAll, allSelected, null, null);

            Button[] pills = { PillZone0, PillZone1, PillZone2, PillZone3 };
            Border[] tags = { PillTag0, PillTag1, PillTag2, PillTag3 };
            TextBlock[] tagTexts = { PillTagTxt0, PillTagTxt1, PillTagTxt2, PillTagTxt3 };
            Border[] swatches = { SwatchZone0, SwatchZone1, SwatchZone2, SwatchZone3 };

            for (int z = 0; z < 4; z++)
            {
                bool activeSingle = !allSelected && _selectedZones.Contains(z);
                ApplyZonePillVisual(pills[z], activeSingle, tags[z], tagTexts[z]);

                bool swatchSelected = allSelected || _selectedZones.Contains(z);
                swatches[z].BorderBrush = swatchSelected
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            }
        }

        private static void ApplyZonePillVisual(Button pill, bool active, Border? tagBadge, TextBlock? tagText)
        {
            pill.Background = active ? ActiveCyanGradient : InactivePillBg;
            pill.BorderBrush = active ? CyanBrush : InactivePillBorder;
            pill.BorderThickness = new Thickness(1);

            if (pill.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock label)
            {
                label.Foreground = active ? Brushes.White : SecondaryTextBrush;
                label.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
            }

            if (tagBadge != null && tagText != null)
            {
                tagBadge.Background = active
                    ? CyanBrush
                    : new SolidColorBrush(Color.FromArgb(0x26, 0x00, 0xE5, 0xFF));
                tagText.Foreground = active
                    ? new SolidColorBrush(Color.FromRgb(0x0A, 0x0D, 0x14))
                    : CyanBrush;
            }
        }

        private void UpdateZoneSwatches(RgbColor[] colors)
        {
            Border[] swatches = { SwatchZone0, SwatchZone1, SwatchZone2, SwatchZone3 };
            for (int z = 0; z < 4; z++)
            {
                Color c = colors[z].ToWpfColor();
                swatches[z].Background = new SolidColorBrush(c);
                swatches[z].Effect = new DropShadowEffect
                {
                    Color = c,
                    BlurRadius = 10,
                    ShadowDepth = 0,
                    Opacity = 0.8
                };
            }
        }

        // =====================================================================
        // CHROMA STUDIO: COLOR WHEEL, VALUE SLIDER, HEX, PALETTES, RANDOMIZERS
        // =====================================================================

        private void OnColorWheelChanged(RgbColor color)
        {
            if (_suppressUiEvents) return;
            UpdateHexAndRgbReadout(color);
            ApplyColorToSelectedZones(color);
        }

        private void SliderWheelValue_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents || _engine == null || ColorWheel == null || LabelWheelValue == null) return;
            LabelWheelValue.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
            ColorWheel.SetValue(e.NewValue, raiseEvent: true);
        }

        private void InputHex_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressUiEvents || HexSwatchPreview == null) return;
            if (RgbColor.TryParseHex(InputHex.Text, out RgbColor c))
            {
                HexSwatchPreview.Background = new SolidColorBrush(c.ToWpfColor());
            }
        }

        private void InputHex_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitHexInput();
                Keyboard.ClearFocus();
            }
        }

        private void InputHex_LostFocus(object sender, RoutedEventArgs e) => CommitHexInput();

        private void CommitHexInput()
        {
            if (!RgbColor.TryParseHex(InputHex.Text, out RgbColor c)) return;
            _suppressUiEvents = true;
            try
            {
                ColorWheel.SetColorRgb(c);
                UpdateHexAndRgbReadout(c);
            }
            finally
            {
                _suppressUiEvents = false;
            }
            ApplyColorToSelectedZones(c);
        }

        private void UpdateHexAndRgbReadout(RgbColor color)
        {
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            try
            {
                string hex = color.ToHex();
                if (!InputHex.IsFocused)
                    InputHex.Text = hex;
                ValRgb.Text = color.ToRgbString();
                Color wpf = color.ToWpfColor();
                HexSwatchPreview.Background = new SolidColorBrush(wpf);
                HexSwatchPreview.Effect = new DropShadowEffect { Color = wpf, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.7 };

                SliderWheelValue.Value = ColorWheel.CurrentValue;
                LabelWheelValue.Text = $"{(int)Math.Round(ColorWheel.CurrentValue * 100)}%";
            }
            finally
            {
                _suppressUiEvents = prev;
            }
        }

        private void ApplyColorToSelectedZones(RgbColor color)
        {
            foreach (int z in _selectedZones)
            {
                _currentZoneColors[z] = color;
                _engine.SetZoneColor(z, color);
            }

            EnsureOmenFluxControl();
            UpdateZoneSwatches(_currentZoneColors);

            _state.State.ZoneColors = _engine.GetZoneColors();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();
        }

        private void ApplyHarmoniousPalette(RgbColor[] palette)
        {
            if (palette == null || palette.Length < 4) return;

            _currentZoneColors = new[] { palette[0], palette[1], palette[2], palette[3] };
            _engine.SetAllColors(_currentZoneColors);
            EnsureOmenFluxControl();

            UpdateZoneSwatches(_currentZoneColors);
            KeyboardWidget.UpdateLighting(_currentZoneColors);

            _suppressUiEvents = true;
            try
            {
                ColorWheel.SetColorRgb(_currentZoneColors[0]);
                UpdateHexAndRgbReadout(_currentZoneColors[0]);
            }
            finally
            {
                _suppressUiEvents = false;
            }

            _state.State.ZoneColors = _engine.GetZoneColors();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();
        }

        private void BuildHarmonicPaletteChips()
        {
            HarmonicPalettesGrid.Children.Clear();

            foreach (HarmonicPalettePreset preset in PaletteGenerator.CuratedPalettes)
            {
                HarmonicPalettePreset captured = preset;
                var card = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x14, 0x1A, 0x28)),
                    BorderBrush = CardBorderNormal,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 4, 6, 4),
                    Margin = new Thickness(2.5),
                    Cursor = Cursors.Hand
                };

                var stack = new StackPanel();
                stack.Children.Add(new TextBlock
                {
                    Text = captured.Name,
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    Margin = new Thickness(0, 0, 0, 3)
                });
                stack.Children.Add(new Border
                {
                    Height = 3,
                    CornerRadius = new CornerRadius(2),
                    Background = CreateFourColorBarBrush(captured.Colors)
                });

                card.Child = stack;
                card.MouseEnter += (_, _) =>
                {
                    card.Background = CardHoverBg;
                    card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0xE5, 0xFF));
                };
                card.MouseLeave += (_, _) =>
                {
                    card.Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x14, 0x1A, 0x28));
                    card.BorderBrush = CardBorderNormal;
                };
                card.MouseLeftButtonDown += (_, _) => ApplyHarmoniousPalette(captured.Colors);

                HarmonicPalettesGrid.Children.Add(card);
            }
        }

        private void BtnRandomizePalette_Click(object sender, RoutedEventArgs e)
        {
            RgbColor[] palette = PaletteGenerator.GenerateHarmonicPalette();
            ApplyHarmoniousPalette(palette);
            _activeProfileName = string.Empty;
            UpdateProfileSelectionVisual(string.Empty);
        }

        private void BtnRandomizeFull_Click(object sender, RoutedEventArgs e)
        {
            RgbColor[] palette = PaletteGenerator.GenerateHarmonicPalette();
            var (chosenEffect, randomSpeed) = PaletteGenerator.PickRandomDynamicEffect();

            ApplyHarmoniousPalette(palette);
            _engine.SetEffect(chosenEffect);
            _engine.Speed = randomSpeed;

            _suppressUiEvents = true;
            try
            {
                SliderSpeed.Value = randomSpeed;
                ValSpeed.Text = $"{randomSpeed:0.0}x";
            }
            finally
            {
                _suppressUiEvents = false;
            }

            UpdateEffectSelectionVisual(chosenEffect);
            _activeProfileName = string.Empty;
            UpdateProfileSelectionVisual(string.Empty);

            _state.State.ActiveProfile = string.Empty;
            _state.State.Effect = chosenEffect.ToDisplayName();
            _state.State.Speed = randomSpeed;
            _state.SaveState();
        }

        // =====================================================================
        // EFFECTS DECK & SPEED/BRIGHTNESS SLIDERS
        // =====================================================================

        private void BuildEffectsDeck()
        {
            EffectsDeck.Children.Clear();
            _effectCards.Clear();

            foreach (EffectType eff in EffectTypeExtensions.StandardDeckEffects)
            {
                EffectType captured = eff;
                var card = new Border
                {
                    Background = CardNormalBg,
                    BorderBrush = CardBorderNormal,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(3, 4, 3, 4),
                    Margin = new Thickness(2.5),
                    Cursor = Cursors.Hand,
                    ToolTip = captured.ToDisplayName()
                };

                var stack = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                stack.Children.Add(new TextBlock
                {
                    Text = captured.ToIconGlyph(),
                    FontSize = 16,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 3)
                });
                stack.Children.Add(new TextBlock
                {
                    Text = captured.ToDisplayName(),
                    FontSize = 8.8,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                });

                card.Child = stack;

                card.MouseEnter += (_, _) =>
                {
                    if (_engine.Effect != captured)
                    {
                        card.Background = CardHoverBg;
                        card.BorderBrush = CardBorderHover;
                    }
                };
                card.MouseLeave += (_, _) =>
                {
                    if (_engine.Effect != captured)
                    {
                        card.Background = CardNormalBg;
                        card.BorderBrush = CardBorderNormal;
                    }
                };
                card.MouseLeftButtonDown += (_, _) =>
                {
                    _engine.SetEffect(captured);
                    EnsureOmenFluxControl();
                    UpdateEffectSelectionVisual(captured);

                    _state.State.Effect = captured.ToDisplayName();
                    _state.State.Owner = "OmenFLUX";
                    _state.SaveState();
                };

                _effectCards[captured] = card;
                EffectsDeck.Children.Add(card);
            }
        }

        private void UpdateEffectSelectionVisual(EffectType activeEffect)
        {
            ExclusiveEffectIndicator.Visibility = activeEffect == EffectType.ApexOverdrive
                ? Visibility.Visible
                : Visibility.Collapsed;

            foreach (var (eff, card) in _effectCards)
            {
                bool active = eff == activeEffect;
                card.Background = active ? CardActiveBg : CardNormalBg;
                card.BorderBrush = active ? CyanBrush : CardBorderNormal;
                card.Effect = active
                    ? new DropShadowEffect { Color = Color.FromRgb(0x00, 0xE5, 0xFF), BlurRadius = 10, ShadowDepth = 0, Opacity = 0.45 }
                    : null;
            }
        }

        private void SliderSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents || _engine == null) return;
            double val = Math.Round(e.NewValue, 1);
            ValSpeed.Text = $"{val:0.0}x";
            _engine.Speed = val;
            EnsureOmenFluxControl();
            _state.State.Speed = val;
            _state.SaveState();
        }

        private void SliderBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_suppressUiEvents || _engine == null) return;
            double val = e.NewValue;
            ValBrightness.Text = $"{(int)Math.Round(val * 100)}%";
            _engine.Brightness = val;
            EnsureOmenFluxControl();
            _state.State.Brightness = val;
            _state.SaveState();
        }

        // =====================================================================
        // SAVED PROFILES VAULT (LOAD, SAVE NEW, RIGHT-CLICK DELETE)
        // =====================================================================

        private void BuildProfilesVault()
        {
            ProfilesVault.Children.Clear();
            _profileCards.Clear();

            List<Profile> profiles = _profiles.GetAllProfiles();
            ProfilesCountBadge.Text = $"({profiles.Count})";

            foreach (Profile prof in profiles)
            {
                Profile captured = prof;
                bool isExclusive = captured.Effect.Equals("Apex Overdrive", StringComparison.OrdinalIgnoreCase)
                                   || captured.Name.Equals("Apex Vanguard", StringComparison.OrdinalIgnoreCase);

                var card = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x12, 0x16, 0x22)),
                    BorderBrush = CardBorderNormal,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(3),
                    MinHeight = 46,
                    Cursor = Cursors.Hand,
                    ToolTip = $"{captured.Name} ({captured.Effect})\nLeft-click to apply • Right-click to delete"
                };

                var outer = new DockPanel { LastChildFill = false };

                // Bottom 4-color gradient bar
                var colorBar = new Border
                {
                    Height = 2.8,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 5, 0, 0),
                    Background = CreateFourColorBarBrush(captured.ZoneColors)
                };
                DockPanel.SetDock(colorBar, Dock.Bottom);
                outer.Children.Add(colorBar);

                // Top icon + meta
                var body = new Grid();
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var iconTxt = new TextBlock
                {
                    Text = ProfileManager.GetProfileIcon(captured.Name),
                    FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(iconTxt, 0);
                body.Children.Add(iconTxt);

                var meta = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0)
                };
                meta.Children.Add(new TextBlock
                {
                    Text = captured.Name,
                    FontSize = 9.8,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var effectTag = new TextBlock
                {
                    Text = isExclusive ? "⚡ Apex Overdrive" : captured.Effect,
                    FontSize = 8.2,
                    FontWeight = isExclusive ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = isExclusive
                        ? new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x00))
                        : CyanBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                meta.Children.Add(effectTag);

                Grid.SetColumn(meta, 1);
                body.Children.Add(meta);
                DockPanel.SetDock(body, Dock.Top);
                outer.Children.Add(body);

                card.Child = outer;

                card.MouseEnter += (_, _) =>
                {
                    if (!string.Equals(_activeProfileName, captured.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        card.Background = CardHoverBg;
                        card.BorderBrush = CardBorderHover;
                    }
                    colorBar.Height = 3.5;
                };
                card.MouseLeave += (_, _) =>
                {
                    if (!string.Equals(_activeProfileName, captured.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        card.Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x12, 0x16, 0x22));
                        card.BorderBrush = CardBorderNormal;
                    }
                    colorBar.Height = 2.8;
                };
                card.MouseLeftButtonDown += (_, _) => LoadProfileIntoStudio(captured);
                card.MouseRightButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    if (CyberDialog.Confirm(
                            this,
                            "DELETE PROFILE",
                            $"Delete profile '{captured.Name}'?",
                            confirmText: "DELETE",
                            isDanger: true))
                    {
                        _profiles.DeleteProfile(captured.Name);
                        if (string.Equals(_activeProfileName, captured.Name, StringComparison.OrdinalIgnoreCase))
                            _activeProfileName = string.Empty;
                        BuildProfilesVault();
                        _tray.RefreshPresetsMenu();
                    }
                };

                _profileCards[captured.Name] = card;
                ProfilesVault.Children.Add(card);
            }

            UpdateProfileSelectionVisual(_activeProfileName);
        }

        private void LoadProfileIntoStudio(Profile profile)
        {
            _activeProfileName = profile.Name;
            _currentZoneColors = profile.ZoneColors;

            EffectType parsedEffect = EffectTypeExtensions.ParseEffectType(profile.Effect);
            _engine.SetAllColors(_currentZoneColors);
            _engine.SetEffect(parsedEffect);
            _engine.Speed = profile.Speed;
            _engine.Brightness = profile.Brightness;

            EnsureOmenFluxControl();

            _state.State.ActiveProfile = profile.Name;
            _state.State.Effect = parsedEffect.ToDisplayName();
            _state.State.Speed = profile.Speed;
            _state.State.Brightness = profile.Brightness;
            _state.State.ZoneColors = _engine.GetZoneColors();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();

            SyncUiFromServices();
        }

        private void UpdateProfileSelectionVisual(string activeName)
        {
            foreach (var (name, card) in _profileCards)
            {
                bool active = !string.IsNullOrEmpty(activeName) &&
                              string.Equals(name, activeName, StringComparison.OrdinalIgnoreCase);
                card.Background = active
                    ? CardActiveBg
                    : new SolidColorBrush(Color.FromArgb(0xD9, 0x12, 0x16, 0x22));
                card.BorderBrush = active ? CyanBrush : CardBorderNormal;
                card.Effect = active
                    ? new DropShadowEffect { Color = Color.FromRgb(0x00, 0xE5, 0xFF), BlurRadius = 10, ShadowDepth = 0, Opacity = 0.4 }
                    : null;
            }
        }

        private void BtnSaveProfile_Click(object sender, RoutedEventArgs e)
        {
            string? name = CyberDialog.Prompt(
                this,
                "SAVE LIGHTING PROFILE",
                "Enter a name for this custom 4-zone RGB profile:",
                confirmText: "SAVE PROFILE");

            if (string.IsNullOrWhiteSpace(name)) return;

            var prof = Profile.Create(
                name: name.Trim(),
                effect: _engine.Effect.ToDisplayName(),
                speed: _engine.Speed,
                brightness: _engine.Brightness,
                colors: _engine.GetZoneColors());

            if (_profiles.SaveProfile(prof))
            {
                _activeProfileName = prof.Name;
                _state.State.ActiveProfile = prof.Name;
                _state.SaveState();
                BuildProfilesVault();
                _tray.RefreshPresetsMenu();
            }
        }

        // =====================================================================
        // PHYSICAL KEYBOARD LIVE TYPING VISUALIZATION
        // =====================================================================

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (InputHex.IsFocused) return;
            Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
            KeyboardWidget.HandleKeyDown(actualKey);
        }

        private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (InputHex.IsFocused) return;
            Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
            KeyboardWidget.HandleKeyUp(actualKey);
        }

        // =====================================================================
        // BRUSH HELPERS
        // =====================================================================

        private static LinearGradientBrush CreateDiagGradient(string startHex, string endHex)
        {
            var brush = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(startHex),
                (Color)ColorConverter.ConvertFromString(endHex),
                new Point(0, 0),
                new Point(1, 1));
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush CreateFourColorBarBrush(RgbColor[] colors)
        {
            var grad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            double[] stops = { 0.0, 0.33, 0.66, 1.0 };
            for (int i = 0; i < 4; i++)
            {
                RgbColor c = colors != null && i < colors.Length ? colors[i] : new RgbColor(255, 255, 255);
                grad.GradientStops.Add(new GradientStop(c.ToWpfColor(), stops[i]));
            }
            grad.Freeze();
            return grad;
        }
    }
}
