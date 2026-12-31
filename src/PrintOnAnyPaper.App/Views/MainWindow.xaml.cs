using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PrintOnAnyPaper.App.Helpers;
using PrintOnAnyPaper.App.ViewModels;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow(AppSettings settings)
    {
        InitializeComponent();
        _vm = new MainViewModel(settings);
        DataContext = _vm;

        SourceInitialized += (_, _) => WindowThemeHelper.ApplyTitleBarTheme(this, _vm.IsDarkTheme);

        PreviewCanvas.OffsetDragged += (x, y) => _vm.OnOffsetDragged(x, y);
        PreviewCanvas.CropChanged += crop => _vm.OnCropChanged(crop);
        PreviewCanvas.CollageTileSelected += (key, item) => _vm.OnCollageTileSelected(key, item);
        PreviewCanvas.CollageTileDragged += (key, x, y) => _vm.OnCollageTileMovedToPosition(key, x, y);
        PreviewCanvas.CollageTileResizeStarted += (key, handle) => _vm.OnCollageTileResizeStarted(key, handle);
        PreviewCanvas.CollageTileResized += (key, scale) => _vm.OnCollageTileResized(key, scale);
        PreviewCanvas.CollageTileResizeEnded += key => _vm.OnCollageTileResizeEnded(key);
        PreviewCanvas.CollageTileDoubleClicked += item => _vm.EnterSingleImageEdit(item);
    }

    private void QueueListItem_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && IsInsideInteractiveChild(src, sender as DependencyObject))
        {
            return;
        }
        if (sender is ListBoxItem { DataContext: QueueItemViewModel item })
        {
            _vm.EnterSingleImageEdit(item);
            e.Handled = true;
        }
    }

    private static bool IsInsideInteractiveChild(DependencyObject source, DependencyObject? stopAt)
    {
        DependencyObject? cur = source;
        while (cur is not null && cur != stopAt)
        {
            if (cur is ButtonBase) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            DropOverlay.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void DropOverlay_DragLeave(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void DropOverlay_Drop(object sender, DragEventArgs e)
    {
        HandleFileDrop(e);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        HandleFileDrop(e);
    }

    private void HandleFileDrop(DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;

        var files = new List<string>();
        foreach (string path in dropped)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.GetFiles(path));
            }
            else
            {
                files.Add(path);
            }
        }

        _vm.AddImageFiles(files);
        e.Handled = true;
    }

    private void ZoomFitButton_Click(object sender, RoutedEventArgs e)
    {
        _vm.ZoomFactor = 1.0;
        PreviewCanvas.ResetPan();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool inTextBox = Keyboard.FocusedElement is TextBox;
        bool inComboBox = Keyboard.FocusedElement is ComboBox or ComboBoxItem;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        if (e.Key == Key.Enter)
        {
            if (Keyboard.FocusedElement is TextBox tb && !tb.IsReadOnly)
            {
                var binding = tb.GetBindingExpression(TextBox.TextProperty);
                binding?.UpdateSource();
                if (Validation.GetHasError(tb))
                {
                    binding?.UpdateTarget();
                }
                tb.SelectAll();
                e.Handled = true;
                return;
            }
            if (_vm.IsCropMode && !inTextBox)
            {
                _vm.IsCropMode = false;
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape)
        {
            if (_vm.IsCropMode)
            {
                _vm.IsCropMode = false;
                e.Handled = true;
                return;
            }
            if (_vm.IsEditingItemFromCollage && !inTextBox)
            {
                _vm.ReturnToCollage();
                e.Handled = true;
                return;
            }
        }

        if (!inTextBox && !inComboBox && _vm.IsCollageMode && _vm.IsCollageMoveUnlocked &&
            !string.IsNullOrEmpty(_vm.SelectedCollageTileKey))
        {
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 5.0 : 0.5;
            if (e.Key == Key.Left) { _vm.NudgeSelectedCollageTile(-step, 0); e.Handled = true; return; }
            if (e.Key == Key.Right) { _vm.NudgeSelectedCollageTile(step, 0); e.Handled = true; return; }
            if (e.Key == Key.Up) { _vm.NudgeSelectedCollageTile(0, -step); e.Handled = true; return; }
            if (e.Key == Key.Down) { _vm.NudgeSelectedCollageTile(0, step); e.Handled = true; return; }
        }

        if (ctrl && e.Key == Key.V && !inTextBox)
        {
            _vm.PasteFromClipboard();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.O)
        {
            if (_vm.AddImagesCommand.CanExecute(null)) _vm.AddImagesCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.P)
        {
            if (_vm.PrintCommand.CanExecute(null)) _vm.PrintCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key is (Key.D0 or Key.NumPad0))
        {
            _vm.ZoomFactor = 1.0;
            PreviewCanvas.ResetPan();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key is (Key.OemPlus or Key.Add))
        {
            if (_vm.ZoomInCommand.CanExecute(null)) _vm.ZoomInCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key is (Key.OemMinus or Key.Subtract))
        {
            if (_vm.ZoomOutCommand.CanExecute(null)) _vm.ZoomOutCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.R && !inTextBox && _vm.IsIndividualMode)
        {
            if (_vm.RotateRightCommand.CanExecute(null)) _vm.RotateRightCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && !inTextBox && !inComboBox && _vm.SelectedItem is not null)
        {
            if (_vm.RemoveItemCommand.CanExecute(_vm.SelectedItem))
            {
                _vm.RemoveItemCommand.Execute(_vm.SelectedItem);
                e.Handled = true;
            }
        }
    }

    private void PreviewCanvas_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            double delta = e.Delta > 0 ? 0.12 : -0.12;
            _vm.ZoomFactor = Math.Clamp(_vm.ZoomFactor + delta, 0.3, 4.0);
            if (_vm.ZoomFactor <= 1.01) PreviewCanvas.ResetPan();
            e.Handled = true;
        }
    }
}
