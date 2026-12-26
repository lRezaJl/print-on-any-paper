using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;

namespace PrintOnAnyPaper.App.ViewModels;

public sealed class QueueItemViewModel : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;
    private ImageSource? _previewImage;
    private ImageSource? _uncroppedPreviewImage;

    public QueueItemViewModel(PrintPageItem model)
    {
        Model = model;
        RefreshThumbnail();
    }

    public PrintPageItem Model { get; }

    public string Id => Model.Id;
    public string DisplayName => Model.DisplayName;

    public bool IsSelected
    {
        get => Model.IsSelected;
        set
        {
            if (Model.IsSelected != value)
            {
                Model.IsSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public int Copies
    {
        get => Model.Copies;
        set
        {
            int clamped = Math.Clamp(value, 1, 999);
            if (Model.Copies != clamped)
            {
                Model.Copies = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CopiesBadge));
            }
        }
    }

    public string PaperBadge => $"{Model.PaperSize.WidthMm:0.#} × {Model.PaperSize.HeightMm:0.#} mm";
    public string CopiesBadge => Model.Copies > 1 ? $"×{Model.Copies}" : string.Empty;
    public string ResolutionBadge => $"{Model.SourcePixelWidth}×{Model.SourcePixelHeight} px";

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        private set
        {
            _thumbnail = value;
            OnPropertyChanged();
        }
    }

    public ImageSource? GetPreviewImage(ColorRenderMode? globalOverride = null)
    {
        if (_previewImage is null)
        {
            RefreshPreview(globalOverride);
        }
        return _previewImage;
    }

    public ImageSource? GetUncroppedPreviewImage(ColorRenderMode? globalOverride = null)
    {
        if (_uncroppedPreviewImage is null)
        {
            var bytes = ImageProcessor.RenderEditedPngBytes(Model, 1400, globalOverride, includeCrop: false);
            _uncroppedPreviewImage = DecodeBitmap(bytes);
        }
        return _uncroppedPreviewImage;
    }

    public void RefreshThumbnail()
    {
        try
        {
            var bytes = ImageProcessor.RenderThumbnailPngBytes(Model, 120);
            Thumbnail = DecodeBitmap(bytes);
        }
        catch
        {
            Thumbnail = null;
        }
    }

    public void InvalidatePreviewCache()
    {
        _previewImage = null;
        _uncroppedPreviewImage = null;
    }

    public void RefreshPreview(ColorRenderMode? globalOverride = null)
    {
        try
        {
            var bytes = ImageProcessor.RenderEditedPngBytes(Model, 1400, globalOverride, includeCrop: true);
            _previewImage = DecodeBitmap(bytes);
            _uncroppedPreviewImage = null;
            RefreshThumbnail();
        }
        catch
        {
            _previewImage = null;
        }
    }

    public void NotifyMetadataChanged()
    {
        OnPropertyChanged(nameof(PaperBadge));
        OnPropertyChanged(nameof(CopiesBadge));
        OnPropertyChanged(nameof(DisplayName));
    }

    private static BitmapImage DecodeBitmap(byte[] pngBytes)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = new MemoryStream(pngBytes);
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
