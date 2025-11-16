using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaunchBoxWPF
{
    public partial class SecondWindow : Window
    {
        public ObservableCollection<AppContainer> Containers { get; } = new();

        private static readonly string SaveDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaunchBox");

        private static readonly string IconCacheDir =
            Path.Combine(SaveDir, "Icons");

        private static readonly string SaveFile =
            Path.Combine(SaveDir, "data.json");

        private AppContainer? _containerInEditMode;

        // --- Win32 interop for window bounds ---
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left; public int Top; public int Right; public int Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_SHOWWINDOW = 0x0040;

        public SecondWindow()
        {
            InitializeComponent();

            Directory.CreateDirectory(SaveDir);
            Directory.CreateDirectory(IconCacheDir);

            SetupTheme();         // sistem temasına göre fırçaları ayarla
            LoadData();           // container + window bounds
            AddAddButtonIfMissing();

            DataContext = this;

            this.Closed += SecondWindow_Closed;
        }

        private void SecondWindow_Closed(object? sender, EventArgs e)
        {
            SaveData();
        }

        // ---------------- THEME / BRUSHES ----------------

        private bool IsDarkTheme()
        {
            try
            {
                object? value = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);

                if (value is int i)
                    return i == 0;   // 0 = dark, 1 = light
            }
            catch { }

            return true;
        }

        private void SetupTheme()
        {
            bool dark = IsDarkTheme();

            if (dark)
            {
                Resources["AppBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(220, 20, 22, 26));
                Resources["ContainerBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(235, 30, 32, 36));
                Resources["PlusBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(90, 47, 49, 54));
                Resources["BorderBrushBrush"] = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255));
                Resources["TextForegroundBrush"] = new SolidColorBrush(Colors.White);
            }
            else
            {
                Resources["AppBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(235, 245, 245, 248));
                Resources["ContainerBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(235, 230, 232, 236));
                Resources["PlusBackgroundBrush"] = new SolidColorBrush(Color.FromArgb(90, 220, 220, 230));
                Resources["BorderBrushBrush"] = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
                Resources["TextForegroundBrush"] = new SolidColorBrush(Colors.Black);
            }
        }

        // ---------------- WINDOW DRAG ----------------

        private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // ---------------- LOAD / SAVE ----------------

        private void AddAddButtonIfMissing()
        {
            if (!Containers.Any(c => c.IsAddButton))
                Containers.Add(new AppContainer { IsAddButton = true });
        }

        private WindowBounds? GetCurrentWindowBounds()
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                var hwnd = helper.Handle;
                if (GetWindowRect(hwnd, out RECT r))
                {
                    return new WindowBounds
                    {
                        Left = r.Left,
                        Top = r.Top,
                        Width = Math.Max(0, r.Right - r.Left),
                        Height = Math.Max(0, r.Bottom - r.Top)
                    };
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("GetCurrentWindowBounds error: " + ex.Message);
            }

            return null;
        }

        private void RestoreWindowBounds(WindowBounds? bounds)
        {
            if (bounds == null) return;

            try
            {
                var helper = new WindowInteropHelper(this);
                var hwnd = helper.Handle;

                SetWindowPos(hwnd, IntPtr.Zero,
                    bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                    SWP_NOZORDER | SWP_SHOWWINDOW);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("RestoreWindowBounds error: " + ex.Message);
            }
        }

        private void LoadData()
        {
            try
            {
                if (!File.Exists(SaveFile))
                {
                    Containers.Add(new AppContainer { Name = "Default" });
                    return;
                }

                string json = File.ReadAllText(SaveFile);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

                var persisted = JsonSerializer.Deserialize<PersistedState>(json, opts);
                if (persisted != null)
                {
                    Containers.Clear();

                    if (persisted.Containers != null)
                    {
                        foreach (var c in persisted.Containers)
                        {
                            if (c.Apps == null)
                                c.Apps = new ObservableCollection<AppEntry>();
                            Containers.Add(c);
                        }
                    }

                    RestoreWindowBounds(persisted.WindowBounds);
                    return;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("LoadData error: " + ex.Message);
            }

            // fallback
            if (!Containers.Any())
                Containers.Add(new AppContainer { Name = "Default" });
        }

        private void SaveData()
        {
            try
            {
                Directory.CreateDirectory(SaveDir);

                var containersToSave = Containers.Where(c => !c.IsAddButton).ToList();

                var state = new PersistedState
                {
                    Containers = containersToSave,
                    WindowBounds = GetCurrentWindowBounds()
                };

                var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SaveFile, json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveData error: " + ex.Message);
            }
        }

        // ---------------- EDIT MODE ----------------

        private void EnterEditMode(AppContainer container)
        {
            if (_containerInEditMode != null && _containerInEditMode != container)
                _containerInEditMode.IsInEditMode = false;

            _containerInEditMode = container;
            _containerInEditMode.IsInEditMode = true;

            // içindeki AppEntry'ler de bayrağı okusun
            foreach (var app in container.Apps)
                app.IsInEditMode = true;
        }

        private void ExitEditMode()
        {
            if (_containerInEditMode != null)
            {
                _containerInEditMode.IsInEditMode = false;
                foreach (var app in _containerInEditMode.Apps)
                    app.IsInEditMode = false;
            }

            _containerInEditMode = null;
        }

        // Sağ tık: edit mode aç
        private void Container_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem item && item.DataContext is AppContainer container)
            {
                if (!container.IsAddButton)
                {
                    EnterEditMode(container);
                    e.Handled = true;
                }
            }
        }

        // Sol tık: + veya container launch
        private void Container_LeftClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppContainer container)
                return;

            if (container.IsAddButton)
            {
                int index = Containers.IndexOf(container);
                var newContainer = new AppContainer { Name = $"Container {Containers.Count}" };
                Containers.Insert(index, newContainer);
                return;
            }

            // Edit moddaysa launch yapma
            if (container.IsInEditMode)
                return;

            // Tüm app'leri çalıştır
            foreach (var app in container.Apps)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(app.FilePath) && File.Exists(app.FilePath))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = app.FilePath,
                            UseShellExecute = true
                        });
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Launch failed: {ex.Message}");
                }
            }
        }

        // App ikonuna tık: edit moddaysa o app'i sil
        private void App_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppEntry entry)
                return;

            // Parent container'ı bul
            DependencyObject? current = fe;
            AppContainer? parent = null;

            while (current != null)
            {
                if (current is FrameworkElement f && f.DataContext is AppContainer ac)
                {
                    parent = ac;
                    break;
                }
                current = VisualTreeHelper.GetParent(current);
            }

            if (parent == null) return;

            if (parent.IsInEditMode)
            {
                parent.Apps.Remove(entry);
                e.Handled = true;
            }
            // değilse event bubble edip container click'i tetiklesin (launch)
        }

        // Container silme
        private void ContainerDelete_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppContainer container)
                return;

            if (!container.IsAddButton)
            {
                Containers.Remove(container);
                if (_containerInEditMode == container)
                    _containerInEditMode = null;
            }
        }

        // ---------------- DRAG & DROP ----------------

        private void ContainersListBox_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;

            e.Handled = true;
        }

        private void ContainersListBox_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                return;

            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0)
                return;

            // Hangi container'a bırakıldı?
            var element = e.OriginalSource as DependencyObject;
            AppContainer? target = null;

            while (element != null)
            {
                if (element is FrameworkElement fe && fe.DataContext is AppContainer ac)
                {
                    target = ac;
                    break;
                }
                element = VisualTreeHelper.GetParent(element);
            }

            if (target == null || target.IsAddButton)
                return;

            Directory.CreateDirectory(IconCacheDir);

            foreach (var filePath in files)
            {
                if (!File.Exists(filePath))
                    continue;

                string launchPath = filePath;
                string iconSourcePath = filePath;

                // kısayol ise hedef EXE'yi bul, ikonu oradan al:
                if (string.Equals(Path.GetExtension(filePath), ".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    string? targetPath = ShellLinkResolver.ResolveShortcut(filePath);
                    if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath))
                    {
                        iconSourcePath = targetPath; // ikon buradan
                        launchPath = filePath;       // ama çalıştırırken .lnk kullan
                    }
                }

                if (target.Apps.Any(a =>
                        a.FilePath.Equals(launchPath, StringComparison.OrdinalIgnoreCase)))
                    continue;

                // ikon çıkar
                string? iconPath = null;
                BitmapSource? bmp = IconExtractor.GetIcon(iconSourcePath);
                if (bmp != null)
                {
                    string iconFile = Path.Combine(IconCacheDir, Guid.NewGuid() + ".png");
                    using var fs = new FileStream(iconFile, FileMode.Create);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bmp));
                    encoder.Save(fs);
                    iconPath = iconFile;
                }

                var entry = new AppEntry
                {
                    DisplayName = Path.GetFileNameWithoutExtension(launchPath),
                    FilePath = launchPath,
                    IconPath = iconPath,
                    IsInEditMode = target.IsInEditMode
                };

                target.Apps.Add(entry);
            }

            // SaveData burada çağrılmıyor → sadece uygulama kapanırken
        }
    }
}
