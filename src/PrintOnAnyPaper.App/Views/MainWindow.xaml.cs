using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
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

        if (e.Key == Key.Escape && _vm.IsCropMode)
        {
            _vm.IsCropMode = false;
            e.Handled = true;
            return;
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

        if (ctrl && e.Key == Key.R && !inTextBox)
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
