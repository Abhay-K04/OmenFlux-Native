using System;
using System.Collections.Generic;
using System.IO;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace OmenFLUX.Services
{
    /// <summary>
    /// Native Windows System Tray controller using WinForms NotifyIcon with a custom
    /// dark cyber-stealth menu renderer.
    /// </summary>
    public sealed class TrayService : IDisposable
    {
        private readonly Action _onOpenStudio;
        private readonly Action _onTakeControl;
        private readonly Action _onReleaseOls;
        private readonly Action<string> _onLoadPreset;
        private readonly Action _onExit;
        private readonly Func<IReadOnlyList<string>> _getPresetNames;

        private WinForms.NotifyIcon? _notifyIcon;
        private Drawing.Icon? _icon;
        private bool _disposed;

        public TrayService(
            Action onOpenStudio,
            Action onTakeControl,
            Action onReleaseOls,
            Action<string> onLoadPreset,
            Action onExit,
            Func<IReadOnlyList<string>> getPresetNames)
        {
            _onOpenStudio = onOpenStudio;
            _onTakeControl = onTakeControl;
            _onReleaseOls = onReleaseOls;
            _onLoadPreset = onLoadPreset;
            _onExit = onExit;
            _getPresetNames = getPresetNames;
        }

        public void Start()
        {
            if (_notifyIcon != null) return;

            _icon = LoadTrayIcon();
            var menu = BuildContextMenu();

            _notifyIcon = new WinForms.NotifyIcon
            {
                Icon = _icon,
                Text = "OmenFLUX — OMEN 16 RGB Studio",
                Visible = true,
                ContextMenuStrip = menu
            };

            _notifyIcon.DoubleClick += (_, _) => _onOpenStudio();
        }

        public void RefreshPresetsMenu()
        {
            if (_notifyIcon == null) return;
            _notifyIcon.ContextMenuStrip = BuildContextMenu();
        }

        private WinForms.ContextMenuStrip BuildContextMenu()
        {
            var menu = new WinForms.ContextMenuStrip
            {
                Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkMenuColorTable()),
                BackColor = Drawing.Color.FromArgb(16, 20, 32),
                ForeColor = Drawing.Color.FromArgb(235, 240, 250),
                ShowImageMargin = false
            };

            var openItem = new WinForms.ToolStripMenuItem("Open Studio")
            {
                Font = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Bold),
                ForeColor = Drawing.Color.FromArgb(0, 229, 255)
            };
            openItem.Click += (_, _) => _onOpenStudio();
            menu.Items.Add(openItem);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            var takeItem = new WinForms.ToolStripMenuItem("⚡ Take Control (OmenFLUX)");
            takeItem.Click += (_, _) => _onTakeControl();
            menu.Items.Add(takeItem);

            var releaseItem = new WinForms.ToolStripMenuItem("🔄 Handover to OMEN Light Studio");
            releaseItem.Click += (_, _) => _onReleaseOls();
            menu.Items.Add(releaseItem);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            var presetsRoot = new WinForms.ToolStripMenuItem("Presets");
            presetsRoot.DropDown.BackColor = Drawing.Color.FromArgb(16, 20, 32);
            presetsRoot.DropDown.ForeColor = Drawing.Color.FromArgb(235, 240, 250);
            if (presetsRoot.DropDown is WinForms.ToolStripDropDownMenu dropDown)
                dropDown.ShowImageMargin = false;

            foreach (string presetName in _getPresetNames())
            {
                string captured = presetName;
                var item = new WinForms.ToolStripMenuItem(captured);
                item.Click += (_, _) => _onLoadPreset(captured);
                presetsRoot.DropDownItems.Add(item);
            }
            menu.Items.Add(presetsRoot);

            menu.Items.Add(new WinForms.ToolStripSeparator());

            var exitItem = new WinForms.ToolStripMenuItem("✖ Exit OmenFLUX")
            {
                ForeColor = Drawing.Color.FromArgb(255, 82, 115)
            };
            exitItem.Click += (_, _) => _onExit();
            menu.Items.Add(exitItem);

            return menu;
        }

        private static Drawing.Icon LoadTrayIcon()
        {
            string baseDir = AppContext.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "Assets", "omenglow.ico"),
                Path.Combine(baseDir, "omenglow.ico")
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    try { return new Drawing.Icon(path); } catch { }
                }
            }

            try
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    Drawing.Icon? extracted = Drawing.Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null) return extracted;
                }
            }
            catch { }

            return Drawing.SystemIcons.Application;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_notifyIcon != null)
            {
                try
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
                catch { }
                _notifyIcon = null;
            }

            try { _icon?.Dispose(); } catch { }
            _icon = null;
        }

        private sealed class DarkMenuColorTable : WinForms.ProfessionalColorTable
        {
            public override Drawing.Color MenuItemSelected => Drawing.Color.FromArgb(28, 38, 60);
            public override Drawing.Color MenuItemBorder => Drawing.Color.FromArgb(0, 229, 255);
            public override Drawing.Color ToolStripDropDownBackground => Drawing.Color.FromArgb(16, 20, 32);
            public override Drawing.Color MenuBorder => Drawing.Color.FromArgb(40, 48, 70);
            public override Drawing.Color SeparatorDark => Drawing.Color.FromArgb(38, 45, 65);
            public override Drawing.Color SeparatorLight => Drawing.Color.FromArgb(38, 45, 65);
        }
    }
}
