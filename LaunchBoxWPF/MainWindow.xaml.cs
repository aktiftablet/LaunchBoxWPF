using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaunchBoxWPF
{
    public partial class MainWindow : Window
    {
        public ObservableCollection<AppContainer> Containers { get; } = new();

        private static readonly string SaveDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaunchBoxWPF");

        private static readonly string IconCacheDir =
            Path.Combine(SaveDir, "Icons");

        private static readonly string SaveFile =
            Path.Combine(SaveDir, "data.json");

        private AppContainer? _containerInEditMode = null;

        public MainWindow()
        {
            InitializeComponent();

            Directory.CreateDirectory(SaveDir);
            Directory.CreateDirectory(IconCacheDir);

            LoadData();
            AddAddButtonIfMissing();

            DataContext = this;

            this.PreviewMouseDown += MainWindow_PreviewMouseDown;
        }

        // ---------------------------------------
        //  LOAD / SAVE
        // ---------------------------------------

        private void AddAddButtonIfMissing()
        {
            if (!Containers.Any(c => c.IsAddButton))
            {
                Containers.Add(new AppContainer { IsAddButton = true });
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

                var json = File.ReadAllText(SaveFile);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var state = JsonSerializer.Deserialize<PersistedState>(json, options);

                if (state?.Containers != null)
                {
                    foreach (var c in state.Containers)
                    {
                        if (c.Apps == null)
                            c.Apps = new ObservableCollection<AppEntry>();
                        Containers.Add(c);
                    }

                    return;
                }
            }
            catch
            {
                // error → fallback
                Containers.Add(new AppContainer { Name = "Default" });
            }
        }

        private void SaveData()
        {
            try
            {
                Directory.CreateDirectory(SaveDir);

                var toSave = Containers.Where(c => !c.IsAddButton).ToList();

                var state = new PersistedState
                {
                    Containers = toSave
                };

                var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SaveFile, json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SaveData error: " + ex.Message);
            }
        }

        // ---------------------------------------
        //  CLICK HANDLERS
        // ---------------------------------------

        // Left-click on a container (normal or +)
        private void Container_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppContainer container)
                return;

            if (container.IsAddButton)
            {
                int index = Containers.IndexOf(container);

                var newContainer = new AppContainer
                {
                    Name = $"Container {Containers.Count}"
                };

                Containers.Insert(index, newContainer);

                SaveData();
                return;
            }

            // Edit mode? Don't launch apps.
            if (container.IsInEditMode)
                return;

            // Launch all apps
            foreach (var app in container.Apps)
            {
                try
                {
                    if (File.Exists(app.FilePath))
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
                    Debug.WriteLine("Launch failed: " + ex.Message);
                }
            }
        }

        // Right-click → enter edit mode
        private void Container_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppContainer container)
                return;

            if (container.IsAddButton)
                return;

            EnterEditMode(container);
        }

        private void EnterEditMode(AppContainer container)
        {
            if (_containerInEditMode != null)
                _containerInEditMode.IsInEditMode = false;

            _containerInEditMode = container;
            container.IsInEditMode = true;
        }

        private void ExitEditMode()
        {
            if (_containerInEditMode != null)
                _containerInEditMode.IsInEditMode = false;

            _containerInEditMode = null;

            SaveData();
        }

        // Clicking outside → exit edit mode
        private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_containerInEditMode == null)
                return;

            var clickedElement = e.OriginalSource as DependencyObject;

            // check if clicked inside
            bool inside = false;
            while (clickedElement != null)
            {
                if (clickedElement is FrameworkElement fe &&
                    fe.DataContext == _containerInEditMode)
                {
                    inside = true;
                    break;
                }

                clickedElement = VisualTreeHelper.GetParent(clickedElement);
            }

            if (!inside)
                ExitEditMode();
        }

        // Delete container (big X)
        private void ContainerDelete_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppContainer container)
                return;

            if (!container.IsAddButton)
            {
                Containers.Remove(container);

                if (_containerInEditMode == container)
                    _containerInEditMode = null;

                SaveData();
            }
        }

        // Delete app entry from container (small x)
        private void AppEntryDelete_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not AppEntry appEntry)
                return;

            if (_containerInEditMode != null)
            {
                _containerInEditMode.Apps.Remove(appEntry);
                e.Handled = true; // Prevent container click from firing
            }
        }

        // ---------------------------------------
        //  DRAG & DROP
        // ---------------------------------------

        

        // Drag over → allow files
        private void ContainersListBox_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;

            e.Handled = true;
        }

        private void ContainersListBox_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;

            e.Handled = true;
        }

        private async void ContainersListBox_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                return;

            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files == null || files.Length == 0)
                return;

            // Hedef container'ı bul
            System.Windows.Point dropPos = e.GetPosition(ContainersListBox);
            HitTestResult hit = VisualTreeHelper.HitTest(ContainersListBox, dropPos);

            if (hit == null)
                return;

            AppContainer? targetContainer = null;

            DependencyObject current = hit.VisualHit;
            while (current != null)
            {
                if (current is FrameworkElement fe && fe.DataContext is AppContainer ac)
                {
                    targetContainer = ac;
                    break;
                }
                current = VisualTreeHelper.GetParent(current);
            }

            if (targetContainer == null || targetContainer.IsAddButton)
                return;

            Directory.CreateDirectory(IconCacheDir);

            foreach (var filePath in files)
            {
                if (!File.Exists(filePath))
                    continue;

                // Duplicate kontrolü
                if (targetContainer.Apps.Any(a =>
                    a.FilePath.Equals(filePath, StringComparison.OrdinalIgnoreCase)))
                    continue;

                // ---- ICON EXTRACT ----
                string? iconPath = null;

                var bmp = IconExtractor.GetIcon(filePath);
                if (bmp != null)
                {
                    string iconFile = Path.Combine(IconCacheDir, Guid.NewGuid() + ".png");

                    using (var fs = new FileStream(iconFile, FileMode.Create))
                    {
                        PngBitmapEncoder encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bmp));
                        encoder.Save(fs);
                    }

                    iconPath = iconFile;
                }

                // ---- AppEntry oluştur ----
                AppEntry entry = new AppEntry
                {
                    DisplayName = System.IO.Path.GetFileNameWithoutExtension(filePath),
                    FilePath = filePath,
                    IconPath = iconPath,
                    IsInEditMode = targetContainer.IsInEditMode
                };

                targetContainer.Apps.Add(entry);
            }

            // UI güncelleme
            ContainersListBox.Items.Refresh();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }



    }

    // Persisted types
    internal class PersistedState
    {
        public List<AppContainer>? Containers { get; set; }
        public WindowBounds? WindowBounds { get; set; }
    }

    internal class WindowBounds
    {
        public int Left { get; set; }
        public int Top { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public class ContainerTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? NormalTemplate { get; set; }
        public DataTemplate? AddTemplate { get; set; }

        public override DataTemplate SelectTemplate(object item, DependencyObject container)
        {
            if (item is AppContainer ac && ac.IsAddButton)
                return AddTemplate!;

            return NormalTemplate!;
        }
    }
}


