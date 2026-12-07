using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OmenFLUX.Models;

namespace OmenFLUX.Controls
{
    /// <summary>
    /// Photorealistic interactive HP OMEN 16 4-Zone Tenkeyless Keyboard widget.
    /// Faithfully reproduces the chassis, speaker grille, 18.4-unit 6-row keycap layout,
    /// WASD white contour borders, tactile bumps, live 4-zone underglow, key-press ripples,
    /// and Bang & Olufsen palmrest deck with Ryzen/RTX/165Hz badges.
    /// </summary>
    public sealed class OmenKeyboardControl : Border
    {
        private sealed record KeyDef(string Label, string Code, double WidthUnits, int Zone, string Special, string SubIcon);

        private sealed class KeyCapVisual
        {
            public required Border RootBorder;
            public required Border SelectionOutline;
            public required Border LedSkirt;
            public required Border UnderglowBand;
            public required Grid RippleHost;
            public required TranslateTransform PressTransform;
            public required int Zone;
            public required bool IsWasd;
        }

        // Mutable shared brushes per zone (0..3) updated in-place at 30 FPS with zero allocations
        private readonly SolidColorBrush[] _zoneSolidBrushes = new SolidColorBrush[4];
        private readonly SolidColorBrush[] _zoneUnderglowBrushes = new SolidColorBrush[4];
        private readonly SolidColorBrush[] _zoneSelectionBrushes = new SolidColorBrush[4];
        private readonly GradientStop[] _chassisGlowStops = new GradientStop[4];

        private readonly Dictionary<string, KeyCapVisual> _keyByCode = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<KeyCapVisual>[] _zoneKeys = { new(), new(), new(), new() };
        private HashSet<int> _selectedZones = new() { 0, 1, 2, 3 };

        private static readonly Brush KeycapNormalBg = CreateVerticalGradient("#222736", "#12151F");
        private static readonly Brush KeycapHoverBg = CreateVerticalGradient("#2C3246", "#181C28");
        private static readonly Brush KeycapWasdBg = CreateVerticalGradient("#262C3D", "#151824");
        private static readonly Brush KeycapPressedBg = new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x17));
        private static readonly Brush KeycapNormalBorder = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
        private static readonly Brush KeycapWasdBorder = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));

        public event Action<int>? ZoneSelected;
        public event Action<int>? KeyTriggered;

        private static readonly KeyDef[][] Layout =
        {
            // Row 0: Function Keys, Power, Delete + Gap + OMEN Diamond, Calc, PrtSc (18.4 units)
            new KeyDef[]
            {
                new("ESC", "Escape", 1.0, 1, "fkey", ""),
                new("F1", "F1", 1.0, 1, "fkey", "⧉"),
                new("F2", "F2", 1.0, 1, "fkey", "🔅"),
                new("F3", "F3", 1.0, 1, "fkey", "🔆"),
                new("F4", "F4", 1.0, 1, "fkey", "⌨"),
                new("F5", "F5", 1.0, 2, "fkey", "🔇"),
                new("F6", "F6", 1.0, 2, "fkey", "🔉"),
                new("F7", "F7", 1.0, 2, "fkey", "🔊"),
                new("F8", "F8", 1.0, 2, "fkey", "⏮"),
                new("F9", "F9", 1.0, 2, "fkey", "⏯"),
                new("F10", "F10", 1.0, 2, "fkey", "⏭"),
                new("F11", "F11", 1.0, 3, "fkey", "🔒"),
                new("F12", "F12", 1.0, 3, "fkey", "⊞"),
                new("⏻", "Power", 1.0, 3, "power-key", ""),
                new("DELETE", "Delete", 1.0, 3, "fkey", ""),
                new("", "", 0.4, -1, "gap", ""),
                new("◆", "OmenKey", 1.0, 3, "omen-key", ""),
                new("🖩", "LaunchCalculator", 1.0, 3, "calc-key", ""),
                new("PRT SC", "PrintScreen", 1.0, 3, "fkey", "")
            },
            // Row 1: Number Row & Backspace + Gap + Insert, Home, PgUp
            new KeyDef[]
            {
                new("`", "Oem3", 1.0, 1, "dual", "~"),
                new("1", "D1", 1.0, 1, "dual", "!"),
                new("2", "D2", 1.0, 1, "dual", "@"),
                new("3", "D3", 1.0, 1, "dual", "#"),
                new("4", "D4", 1.0, 1, "dual", "$"),
                new("5", "D5", 1.0, 2, "dual", "%"),
                new("6", "D6", 1.0, 2, "dual", "^"),
                new("7", "D7", 1.0, 2, "dual", "&"),
                new("8", "D8", 1.0, 2, "dual", "*"),
                new("9", "D9", 1.0, 2, "dual", "("),
                new("0", "D0", 1.0, 2, "dual", ")"),
                new("-", "OemMinus", 1.0, 3, "dual", "_"),
                new("=", "OemPlus", 1.0, 3, "dual", "+"),
                new("BACKSPACE", "Back", 2.0, 3, "backspace-key", "⟵"),
                new("", "", 0.4, -1, "gap", ""),
                new("INSERT", "Insert", 1.0, 3, "nav-key", ""),
                new("HOME", "Home", 1.0, 3, "nav-key", ""),
                new("PG UP", "PageUp", 1.0, 3, "nav-key", "")
            },
            // Row 2: QWERTY Row & Backslash + Gap + Pause, End, PgDn
            new KeyDef[]
            {
                new("TAB", "Tab", 1.5, 1, "tab-key", "⇥"),
                new("Q", "Q", 1.0, 1, "", ""),
                new("W", "W", 1.0, 0, "wasd", ""),
                new("E", "E", 1.0, 1, "", ""),
                new("R", "R", 1.0, 2, "", ""),
                new("T", "T", 1.0, 2, "", ""),
                new("Y", "Y", 1.0, 2, "", ""),
                new("U", "U", 1.0, 2, "", ""),
                new("I", "I", 1.0, 2, "", ""),
                new("O", "O", 1.0, 2, "", ""),
                new("P", "P", 1.0, 3, "", ""),
                new("[", "OemOpenBrackets", 1.0, 3, "dual", "{"),
                new("]", "Oem6", 1.0, 3, "dual", "}"),
                new("\\", "Oem5", 1.5, 3, "dual", "|"),
                new("", "", 0.4, -1, "gap", ""),
                new("PAUSE", "Pause", 1.0, 3, "nav-key", ""),
                new("END", "End", 1.0, 3, "nav-key", ""),
                new("PG DN", "Next", 1.0, 3, "nav-key", "")
            },
            // Row 3: Home Row & Enter + Gap + Empty Chassis Spacer
            new KeyDef[]
            {
                new("CAPS LOCK", "Capital", 1.75, 1, "caps-key", ""),
                new("A", "A", 1.0, 0, "wasd", ""),
                new("S", "S", 1.0, 0, "wasd", ""),
                new("D", "D", 1.0, 0, "wasd", ""),
                new("F", "F", 1.0, 2, "tactile", ""),
                new("G", "G", 1.0, 2, "", ""),
                new("H", "H", 1.0, 2, "", ""),
                new("J", "J", 1.0, 2, "tactile", ""),
                new("K", "K", 1.0, 2, "", ""),
                new("L", "L", 1.0, 2, "", ""),
                new(";", "Oem1", 1.0, 3, "dual", ":"),
                new("'", "OemQuotes", 1.0, 3, "dual", "\""),
                new("ENTER", "Return", 2.25, 3, "enter-key", "↵"),
                new("", "", 0.4, -1, "gap", ""),
                new("", "", 3.0, -1, "spacer", "")
            },
            // Row 4: Shift Row & Inverted-T Up Arrow
            new KeyDef[]
            {
                new("SHIFT", "LeftShift", 2.25, 1, "shift-key", "⇧"),
                new("Z", "Z", 1.0, 1, "", ""),
                new("X", "X", 1.0, 1, "", ""),
                new("C", "C", 1.0, 1, "", ""),
                new("V", "V", 1.0, 2, "", ""),
                new("B", "B", 1.0, 2, "", ""),
                new("N", "N", 1.0, 2, "", ""),
                new("M", "M", 1.0, 2, "", ""),
                new(",", "OemComma", 1.0, 2, "dual", "<"),
                new(".", "OemPeriod", 1.0, 2, "dual", ">"),
                new("/", "OemQuestion", 1.0, 3, "dual", "?"),
                new("SHIFT", "RightShift", 2.75, 3, "shift-key", "⇧"),
                new("", "", 0.4, -1, "gap", ""),
                new("", "", 1.0, -1, "spacer", ""),
                new("↑", "Up", 1.0, 3, "arrow-key", ""),
                new("", "", 1.0, -1, "spacer", "")
            },
            // Row 5: Spacebar & Full Inverted-T Arrows
            new KeyDef[]
            {
                new("CTRL", "LeftCtrl", 1.25, 1, "mod-key", ""),
                new("FN", "FnLeft", 1.25, 1, "mod-key", ""),
                new("⊞", "LWin", 1.25, 1, "win-key", ""),
                new("ALT", "LeftAlt", 1.25, 1, "mod-key", ""),
                new("", "Space", 6.0, 2, "space-key", ""),
                new("ALT", "RightAlt", 1.0, 2, "mod-key", ""),
                new("≡", "Apps", 1.0, 2, "mod-key", ""),
                new("FN", "FnRight", 1.0, 3, "mod-key", ""),
                new("CTRL", "RightCtrl", 1.0, 3, "mod-key", ""),
                new("", "", 0.4, -1, "gap", ""),
                new("←", "Left", 1.0, 3, "arrow-key", ""),
                new("↓", "Down", 1.0, 3, "arrow-key", ""),
                new("→", "Right", 1.0, 3, "arrow-key", "")
            }
        };

        public OmenKeyboardControl()
        {
            RgbColor[] defaults =
            {
                new(255, 0, 80),
                new(0, 200, 255),
                new(140, 0, 255),
                new(0, 255, 170)
            };

            double[] offsets = { 0.0, 0.33, 0.66, 1.0 };
            for (int z = 0; z < 4; z++)
            {
                _zoneSolidBrushes[z] = new SolidColorBrush(defaults[z].ToWpfColor());
                _zoneUnderglowBrushes[z] = new SolidColorBrush(defaults[z].ToWpfColor(72));
                _zoneSelectionBrushes[z] = new SolidColorBrush(defaults[z].ToWpfColor(235));
                _chassisGlowStops[z] = new GradientStop(defaults[z].ToWpfColor(), offsets[z]);
            }

            // Chassis container styling
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0D, 0x13));
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(11);
            Padding = new Thickness(12, 8, 12, 6);
            ClipToBounds = true;
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 8,
                Direction = 270,
                Opacity = 0.72
            };

            var rootGrid = new Grid();

            // 1. Ambient blurred 4-zone underglow behind keys
            var glowGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5)
            };
            for (int z = 0; z < 4; z++) glowGrad.GradientStops.Add(_chassisGlowStops[z]);

            var underglowRect = new Rectangle
            {
                Fill = glowGrad,
                Opacity = 0.20,
                IsHitTestVisible = false,
                Margin = new Thickness(-12, -8, -12, -6),
                Effect = new BlurEffect { Radius = 36, KernelType = KernelType.Gaussian }
            };
            rootGrid.Children.Add(underglowRect);

            // 2. Main vertical stack: Speaker Grille + Key Matrix + Palmrest Deck
            var contentStack = new StackPanel { Orientation = Orientation.Vertical };

            // Top speaker grille mesh
            var grille = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(0, 0, 0, 6),
                Opacity = 0.75,
                Background = CreateSpeakerGrilleBrush()
            };
            contentStack.Children.Add(grille);

            // 6-row keycap matrix
            var matrixStack = new StackPanel { Orientation = Orientation.Vertical };
            for (int r = 0; r < Layout.Length; r++)
            {
                var rowGrid = new Grid
                {
                    Margin = new Thickness(0, 0, 0, r < Layout.Length - 1 ? 3.5 : 0)
                };

                KeyDef[] rowDefs = Layout[r];
                for (int c = 0; c < rowDefs.Length; c++)
                {
                    KeyDef kd = rowDefs[c];
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(kd.WidthUnits, GridUnitType.Star)
                    });

                    if (kd.Special == "gap" || kd.Special == "spacer" || kd.Zone < 0)
                        continue;

                    KeyCapVisual keyCap = CreateKeyCap(kd, r == 0);
                    keyCap.RootBorder.Margin = new Thickness(c == 0 ? 0 : 1.75, 0, c == rowDefs.Length - 1 ? 0 : 1.75, 0);
                    Grid.SetColumn(keyCap.RootBorder, c);
                    rowGrid.Children.Add(keyCap.RootBorder);

                    if (!string.IsNullOrEmpty(kd.Code))
                        _keyByCode[kd.Code] = keyCap;
                    if (kd.Zone >= 0 && kd.Zone < 4)
                        _zoneKeys[kd.Zone].Add(keyCap);
                }

                matrixStack.Children.Add(rowGrid);
            }
            contentStack.Children.Add(matrixStack);

            // 3. Bottom HP OMEN Palmrest Deck
            contentStack.Children.Add(BuildPalmrestDeck());

            rootGrid.Children.Add(contentStack);
            Child = rootGrid;
        }

        private KeyCapVisual CreateKeyCap(KeyDef kd, bool isFnRow)
        {
            bool isWasd = kd.Special == "wasd";
            int z = kd.Zone;

            var pressTransform = new TranslateTransform(0, 0);

            var rootBorder = new Border
            {
                Height = isFnRow ? 25 : 40,
                CornerRadius = new CornerRadius(4.5),
                Background = isWasd ? KeycapWasdBg : KeycapNormalBg,
                BorderBrush = isWasd ? KeycapWasdBorder : KeycapNormalBorder,
                BorderThickness = isWasd ? new Thickness(1.5) : new Thickness(1),
                Cursor = Cursors.Hand,
                RenderTransform = pressTransform,
                SnapsToDevicePixels = true,
                ClipToBounds = true
            };

            var innerGrid = new Grid();

            // Subtle colored underglow bleed near bottom of keycap
            var underglowBand = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = isFnRow ? 8 : 13,
                Opacity = isWasd ? 0.55 : 0.38,
                Background = _zoneUnderglowBrushes[z],
                IsHitTestVisible = false,
                Effect = new BlurEffect { Radius = 7 }
            };
            innerGrid.Children.Add(underglowBand);

            // Crisp 2.5px colored bottom LED skirt matching CSS border-bottom
            var ledSkirt = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Height = 2.6,
                Background = _zoneSolidBrushes[z],
                IsHitTestVisible = false
            };
            innerGrid.Children.Add(ledSkirt);

            // Selected-zone outline
            var selectionOutline = new Border
            {
                CornerRadius = new CornerRadius(4),
                BorderBrush = _zoneSelectionBrushes[z],
                BorderThickness = new Thickness(1.5),
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            innerGrid.Children.Add(selectionOutline);

            // Ripple host
            var rippleHost = new Grid
            {
                IsHitTestVisible = false,
                ClipToBounds = true
            };
            innerGrid.Children.Add(rippleHost);

            // Key label & sub-icon
            var labelStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            if (!string.IsNullOrEmpty(kd.SubIcon))
            {
                labelStack.Children.Add(new TextBlock
                {
                    Text = kd.SubIcon,
                    FontSize = isFnRow ? 7.5 : 8.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x96, 0xAB)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, isFnRow ? -1 : 0)
                });
            }

            if (!string.IsNullOrEmpty(kd.Label))
            {
                Brush fg = new SolidColorBrush(Color.FromRgb(0xDD, 0xE4, 0xF0));
                double fontSize = isFnRow ? 8.0 : 10.0;
                FontWeight weight = FontWeights.Bold;

                if (isWasd)
                {
                    fg = Brushes.White;
                    fontSize = 11.0;
                    weight = FontWeights.ExtraBold;
                }
                else if (kd.Special == "omen-key")
                {
                    fg = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x55));
                    fontSize = 11.0;
                }
                else if (kd.Special == "power-key")
                {
                    fg = new SolidColorBrush(Color.FromRgb(0xFF, 0x52, 0x52));
                    fontSize = 11.0;
                }
                else if (kd.Special == "arrow-key")
                {
                    fg = Brushes.White;
                    fontSize = 11.0;
                    weight = FontWeights.Black;
                }
                else if (kd.Label.Length >= 5 && !isFnRow)
                {
                    fontSize = 7.8;
                }

                labelStack.Children.Add(new TextBlock
                {
                    Text = kd.Label,
                    FontSize = fontSize,
                    FontWeight = weight,
                    Foreground = fg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                });
            }

            innerGrid.Children.Add(labelStack);

            // Tactile bump on W, F, J
            if (kd.Special == "tactile" || kd.Label == "W")
            {
                innerGrid.Children.Add(new Border
                {
                    Width = 7,
                    Height = 1.6,
                    CornerRadius = new CornerRadius(1),
                    Background = new SolidColorBrush(Color.FromArgb(0xBF, 0xFF, 0xFF, 0xFF)),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 4.5),
                    IsHitTestVisible = false
                });
            }

            rootBorder.Child = innerGrid;

            var visual = new KeyCapVisual
            {
                RootBorder = rootBorder,
                SelectionOutline = selectionOutline,
                LedSkirt = ledSkirt,
                UnderglowBand = underglowBand,
                RippleHost = rippleHost,
                PressTransform = pressTransform,
                Zone = z,
                IsWasd = isWasd
            };

            rootBorder.MouseEnter += (_, _) =>
            {
                rootBorder.Background = KeycapHoverBg;
                underglowBand.Opacity = 0.72;
            };
            rootBorder.MouseLeave += (_, _) =>
            {
                rootBorder.Background = isWasd ? KeycapWasdBg : KeycapNormalBg;
                underglowBand.Opacity = isWasd ? 0.55 : 0.38;
                pressTransform.Y = 0;
            };
            rootBorder.MouseLeftButtonDown += (_, e) =>
            {
                pressTransform.Y = 1.8;
                rootBorder.Background = KeycapPressedBg;
                TriggerRipple(visual);
                ZoneSelected?.Invoke(z);
                KeyTriggered?.Invoke(z);
                e.Handled = true;
            };
            rootBorder.MouseLeftButtonUp += (_, _) =>
            {
                pressTransform.Y = 0;
                rootBorder.Background = isWasd ? KeycapWasdBg : KeycapNormalBg;
            };

            return visual;
        }

        private static UIElement BuildPalmrestDeck()
        {
            var topRule = new Border
            {
                Margin = new Thickness(0, 7, 0, 0),
                Padding = new Thickness(0, 6, 0, 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                MinHeight = 32
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: BANG & OLUFSEN
            var boText = new TextBlock
            {
                Text = "BANG & OLUFSEN",
                FontSize = 8,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(2, 0, 0, 0)
            };
            Grid.SetColumn(boText, 0);
            grid.Children.Add(boText);

            // Center: Touchpad
            var touchpad = new Border
            {
                Width = 140,
                Height = 26,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0x0D, 0x10, 0x18)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            touchpad.MouseEnter += (_, _) => touchpad.BorderBrush = new SolidColorBrush(Color.FromArgb(0x4D, 0x00, 0xE5, 0xFF));
            touchpad.MouseLeave += (_, _) => touchpad.BorderBrush = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
            Grid.SetColumn(touchpad, 1);
            grid.Children.Add(touchpad);

            // Right: AMD RYZEN / NVIDIA RTX / 165Hz Badges
            var badges = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };

            // AMD RYZEN badge
            badges.Children.Add(CreateMicroBadge(
                new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromRgb(0xFF, 0x45, 0x00), 0.0),
                    new(Color.FromRgb(0xB2, 0x22, 0x22), 0.45),
                    new(Color.FromRgb(0x18, 0x18, 0x18), 0.46),
                    new(Color.FromRgb(0x10, 0x10, 0x10), 1.0)
                }, new Point(0, 0), new Point(1, 1)),
                Color.FromArgb(0x66, 0xFF, 0x45, 0x00),
                ("AMD", 5.5, Colors.White),
                ("RYZEN", 7.0, Colors.White),
                ("7000 SERIES 7", 4.8, Color.FromRgb(0xFF, 0xA5, 0x00))));

            // NVIDIA RTX badge
            var rtxBadge = CreateMicroBadge(
                new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromRgb(0x76, 0xB9, 0x00), 0.0),
                    new(Color.FromRgb(0x5E, 0x94, 0x00), 0.34),
                    new(Color.FromRgb(0x14, 0x14, 0x14), 0.35),
                    new(Color.FromRgb(0x0D, 0x0D, 0x0D), 1.0)
                }, new Point(0.5, 0), new Point(0.5, 1)),
                Color.FromArgb(0x66, 0x76, 0xB9, 0x00),
                ("NVIDIA", 5.5, Colors.Black),
                ("GEFORCE RTX", 6.0, Colors.White));
            rtxBadge.Margin = new Thickness(6, 0, 0, 0);
            badges.Children.Add(rtxBadge);

            // 165Hz badge
            var hzBadge = CreateMicroBadge(
                CreateVerticalGradient("#1C2333", "#0E121A"),
                Color.FromArgb(0x4D, 0x00, 0xE5, 0xFF),
                ("165Hz", 7.5, Color.FromRgb(0x00, 0xE5, 0xFF)),
                ("REFRESH RATE", 4.8, Color.FromRgb(0x8E, 0x96, 0xAB)));
            hzBadge.Margin = new Thickness(6, 0, 0, 0);
            badges.Children.Add(hzBadge);

            Grid.SetColumn(badges, 2);
            grid.Children.Add(badges);

            topRule.Child = grid;
            return topRule;
        }

        private static Border CreateMicroBadge(
            Brush bg,
            Color borderColor,
            params (string Text, double Size, Color Foreground)[] lines)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            foreach (var (text, size, fg) in lines)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = size,
                    FontWeight = FontWeights.Black,
                    FontFamily = new FontFamily("Consolas"),
                    Foreground = new SolidColorBrush(fg),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    LineHeight = size + 1.5,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight
                });
            }

            return new Border
            {
                Background = bg,
                BorderBrush = new SolidColorBrush(borderColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 2.5, 5, 2.5),
                Child = stack
            };
        }

        public void UpdateLighting(RgbColor[] colors)
        {
            if (colors == null || colors.Length < 4) return;

            for (int z = 0; z < 4; z++)
            {
                Color c = colors[z].ToWpfColor();
                _zoneSolidBrushes[z].Color = c;
                _zoneUnderglowBrushes[z].Color = colors[z].ToWpfColor(82);
                _zoneSelectionBrushes[z].Color = colors[z].ToWpfColor(235);
                _chassisGlowStops[z].Color = c;
            }
        }

        public void SetSelectedZones(HashSet<int> zones)
        {
            _selectedZones = new HashSet<int>(zones);
            bool showIndividual = _selectedZones.Count < 4;
            for (int z = 0; z < 4; z++)
            {
                double outlineOpacity = showIndividual && _selectedZones.Contains(z) ? 0.9 : 0.0;
                foreach (KeyCapVisual kv in _zoneKeys[z])
                {
                    kv.SelectionOutline.Opacity = outlineOpacity;
                }
            }
        }

        public void HandleKeyDown(Key key)
        {
            if (_keyByCode.TryGetValue(key.ToString(), out KeyCapVisual? kv))
            {
                kv.PressTransform.Y = 1.8;
                kv.RootBorder.Background = KeycapPressedBg;
                TriggerRipple(kv);
            }
        }

        public void HandleKeyUp(Key key)
        {
            if (_keyByCode.TryGetValue(key.ToString(), out KeyCapVisual? kv))
            {
                kv.PressTransform.Y = 0;
                kv.RootBorder.Background = kv.IsWasd ? KeycapWasdBg : KeycapNormalBg;
            }
        }

        private void TriggerRipple(KeyCapVisual kv)
        {
            var scale = new ScaleTransform(0.6, 0.6);
            var ellipse = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = new RadialGradientBrush(
                    _zoneSolidBrushes[kv.Zone].Color,
                    Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale,
                Opacity = 0.85,
                IsHitTestVisible = false
            };

            kv.RippleHost.Children.Add(ellipse);

            var dur = TimeSpan.FromMilliseconds(420);
            var scaleAnim = new DoubleAnimation(0.6, 4.2, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var fadeAnim = new DoubleAnimation(0.85, 0.0, dur);
            fadeAnim.Completed += (_, _) => kv.RippleHost.Children.Remove(ellipse);

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            ellipse.BeginAnimation(OpacityProperty, fadeAnim);
        }

        private static LinearGradientBrush CreateVerticalGradient(string topHex, string bottomHex)
        {
            var top = (Color)ColorConverter.ConvertFromString(topHex);
            var bottom = (Color)ColorConverter.ConvertFromString(bottomHex);
            var brush = new LinearGradientBrush(top, bottom, new Point(0.5, 0), new Point(0.5, 1));
            brush.Freeze();
            return brush;
        }

        private static DrawingBrush CreateSpeakerGrilleBrush()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
                null,
                new EllipseGeometry(new Point(1.5, 1.5), 0.9, 0.9)));
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)),
                null,
                new EllipseGeometry(new Point(4.0, 4.0), 0.9, 0.9)));

            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 5, 5),
                ViewportUnits = BrushMappingMode.Absolute
            };
            brush.Freeze();
            return brush;
        }
    }
}
