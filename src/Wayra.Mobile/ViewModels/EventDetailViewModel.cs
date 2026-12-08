using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wayra.Domain.Contracts;
using Wayra.Domain.Maps;
using Wayra.Domain.Models;
using Wayra.Mobile.Services;

namespace Wayra.Mobile.ViewModels;

public sealed partial class EventDetailViewModel : ViewModelBase
{
    private readonly AppShellViewModel _shell;
    private readonly IWayraApiClient _api;
    private readonly IMapLauncher _mapLauncher;
    private readonly TripDetailDto _trip;
    private readonly Action _onMutated;
    private readonly Action _onDeleted;

    private TripEventDto _event;
    private CancellationTokenSource? _mapCts;
    private Task _pendingMapLoadTask = Task.CompletedTask;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private string dateLabel = string.Empty;

    [ObservableProperty]
    private string timeRangeLabel = string.Empty;

    [ObservableProperty]
    private string durationLabel = string.Empty;

    [ObservableProperty]
    private string categoryLabel = "Activity";

    [ObservableProperty]
    private string costLabel = "$0.00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActivityCategory))]
    private bool isMealCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocation))]
    [NotifyPropertyChangedFor(nameof(GoogleMapsUri))]
    private string location = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoogleMapsUri))]
    [NotifyPropertyChangedFor(nameof(HasResolvedCoordinates))]
    private double? resolvedLatitude;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoogleMapsUri))]
    [NotifyPropertyChangedFor(nameof(HasResolvedCoordinates))]
    private double? resolvedLongitude;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GoogleMapsUri))]
    private string? locationPlaceId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapPlaceholderSubtext))]
    private bool isLoadingMapPreview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyMapImage))]
    [NotifyPropertyChangedFor(nameof(ShowFallbackMapPlaceholder))]
    private bool hasStaticMapImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnyMapImage))]
    [NotifyPropertyChangedFor(nameof(ShowFallbackMapPlaceholder))]
    private bool hasTileMapPreview;

    [ObservableProperty]
    private string mapBadgeLabel = "Google Maps";

    [ObservableProperty]
    private Bitmap? staticMapBitmap;

    [ObservableProperty]
    private double tileGridLeft;

    [ObservableProperty]
    private double tileGridTop;

    [ObservableProperty]
    private Bitmap? tile00;

    [ObservableProperty]
    private Bitmap? tile01;

    [ObservableProperty]
    private Bitmap? tile02;

    [ObservableProperty]
    private Bitmap? tile10;

    [ObservableProperty]
    private Bitmap? tile11;

    [ObservableProperty]
    private Bitmap? tile12;

    [ObservableProperty]
    private Bitmap? tile20;

    [ObservableProperty]
    private Bitmap? tile21;

    [ObservableProperty]
    private Bitmap? tile22;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    private string notes = string.Empty;

    [ObservableProperty]
    private bool isDeleting;

    [ObservableProperty]
    private bool isConfirmingDelete;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public EventDetailViewModel(
        AppShellViewModel shell,
        IWayraApiClient apiClient,
        TripDetailDto trip,
        TripEventDto eventModel,
        Action onMutated,
        Action onDeleted,
        IMapLauncher? mapLauncher = null)
    {
        _shell = shell;
        _api = apiClient;
        _mapLauncher = mapLauncher ?? new AvaloniaMapLauncher();
        _trip = trip;
        _event = eventModel;
        _onMutated = onMutated;
        _onDeleted = onDeleted;

        ApplyEvent(eventModel);
    }

    public TripEventDto Model => _event;
    public bool IsActivityCategory => !IsMealCategory;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Location);
    public bool HasResolvedCoordinates => ResolvedLatitude.HasValue && ResolvedLongitude.HasValue;
    public bool HasAnyMapImage => HasStaticMapImage || HasTileMapPreview;
    public bool ShowFallbackMapPlaceholder => !HasAnyMapImage;
    public string MapPlaceholderSubtext => IsLoadingMapPreview ? "Loading map preview..." : "Tap to open in Google Maps";
    public Uri? GoogleMapsUri => GoogleMapsUrlBuilder.BuildSearchUri(
        Location,
        ResolvedLatitude,
        ResolvedLongitude,
        LocationPlaceId,
        _trip.Destination);
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public Task WaitForMapPreviewAsync() => _pendingMapLoadTask;

    [RelayCommand]
    private async Task OpenInMapsAsync()
    {
        var uri = GoogleMapsUri;
        if (uri is null)
        {
            return;
        }

        ErrorMessage = null;
        var launched = await _mapLauncher.LaunchUriAsync(uri);
        if (!launched)
        {
            ErrorMessage = "Could not open Google Maps on this device.";
        }
    }

    [RelayCommand]
    private void EditEvent()
    {
        if (IsDeleting) return;
        _shell.PushEventEditor(_trip, _event.EventDate, _event.StartMinute, _event, updated =>
        {
            ApplyEvent(updated);
            _onMutated();
        });
    }

    [RelayCommand]
    private void RequestDelete() => IsConfirmingDelete = true;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (IsDeleting) return;
        IsDeleting = true;
        ErrorMessage = null;
        try
        {
            await _api.DeleteTripEventAsync(_trip.Id, _event.Id);
            CancelAndClearMapPreview();
            _onDeleted();
        }
        catch (WayraApiException ex)
        {
            IsConfirmingDelete = false;
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private void ApplyEvent(TripEventDto ev)
    {
        _event = ev;
        Title = ev.Title;
        DateLabel = ev.EventDate.ToString("dddd, MMM d, yyyy", CultureInfo.InvariantCulture);
        TimeRangeLabel = TimeFormatHelper.FormatRangeAmPm(ev.StartMinute, ev.EndMinute);
        DurationLabel = TimeFormatHelper.FormatDuration(ev.StartMinute, ev.EndMinute);
        IsMealCategory = ev.Category == ExpenseCategory.Meal;
        CategoryLabel = MoneyFormatHelper.GetCategorySingularName(ev.Category);
        CostLabel = MoneyFormatHelper.FormatCurrency(ev.Cost);
        Location = ev.Location;
        ResolvedLatitude = ev.LocationLatitude;
        ResolvedLongitude = ev.LocationLongitude;
        LocationPlaceId = ev.LocationPlaceId;
        Notes = ev.Notes;

        _pendingMapLoadTask = LoadMapPreviewAsync(ev);
    }

    private async Task LoadMapPreviewAsync(TripEventDto ev)
    {
        CancelAndClearMapPreview();

        if (string.IsNullOrWhiteSpace(ev.Location))
        {
            IsLoadingMapPreview = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _mapCts = cts;
        var ct = cts.Token;

        IsLoadingMapPreview = true;
        MapBadgeLabel = !string.IsNullOrWhiteSpace(ev.LocationPlaceId) ? "Google Maps" : "Map";

        try
        {
            var coords = await ResolveEventCoordinatesAsync(ev, ct);
            if (ct.IsCancellationRequested || coords is null)
            {
                return;
            }

            ResolvedLatitude = coords.Value.Lat;
            ResolvedLongitude = coords.Value.Lon;

            var staticBytes = await _api.GetStaticMapImageAsync(coords.Value.Lat, coords.Value.Lon, 15, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (staticBytes is { Length: > 0 })
            {
                StaticMapBitmap = SafeBitmapLoader.TryDecode(staticBytes);
                HasStaticMapImage = true;
                MapBadgeLabel = "Google Maps";
                return;
            }

            var grid = WebMercatorProjection.ComputeCentered3x3Grid(coords.Value.Lat, coords.Value.Lon, 15);
            TileGridLeft = grid.GridCanvasLeft;
            TileGridTop = grid.GridCanvasTop;

            var tileTasks = grid.Tiles
                .Select(t => _api.GetMapTileImageAsync(t.Zoom, t.TileX, t.TileY, ct))
                .ToArray();
            var tileBytes = await Task.WhenAll(tileTasks);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (tileBytes[4] is { Length: > 0 } || tileBytes.Any(b => b is { Length: > 0 }))
            {
                Tile00 = SafeBitmapLoader.TryDecode(tileBytes[0]);
                Tile01 = SafeBitmapLoader.TryDecode(tileBytes[1]);
                Tile02 = SafeBitmapLoader.TryDecode(tileBytes[2]);
                Tile10 = SafeBitmapLoader.TryDecode(tileBytes[3]);
                Tile11 = SafeBitmapLoader.TryDecode(tileBytes[4]);
                Tile12 = SafeBitmapLoader.TryDecode(tileBytes[5]);
                Tile20 = SafeBitmapLoader.TryDecode(tileBytes[6]);
                Tile21 = SafeBitmapLoader.TryDecode(tileBytes[7]);
                Tile22 = SafeBitmapLoader.TryDecode(tileBytes[8]);
                HasTileMapPreview = true;
                MapBadgeLabel = "OpenStreetMap";
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by event update or delete.
        }
        catch (WayraApiException)
        {
            // Leave the interactive fallback map card active so tap-to-open still works.
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoadingMapPreview = false;
            }
        }
    }

    private async Task<(double Lat, double Lon)?> ResolveEventCoordinatesAsync(TripEventDto ev, CancellationToken ct)
    {
        if (ev.LocationLatitude.HasValue && ev.LocationLongitude.HasValue)
        {
            return (ev.LocationLatitude.Value, ev.LocationLongitude.Value);
        }

        if (!string.IsNullOrWhiteSpace(ev.LocationPlaceId))
        {
            var resolved = await _api.ResolvePlaceAsync(ev.LocationPlaceId, ct);
            if (resolved?.Latitude is not null && resolved.Longitude is not null)
            {
                return (resolved.Latitude.Value, resolved.Longitude.Value);
            }
        }

        var search = await _api.SearchPlacesAsync(ev.Location, _trip.Destination, ct);
        if (search.Suggestions.Count == 0)
        {
            return null;
        }

        var first = search.Suggestions[0];
        if (first.Latitude.HasValue && first.Longitude.HasValue)
        {
            return (first.Latitude.Value, first.Longitude.Value);
        }

        if (!string.IsNullOrWhiteSpace(first.PlaceId))
        {
            var resolved = await _api.ResolvePlaceAsync(first.PlaceId, ct);
            if (resolved?.Latitude is not null && resolved.Longitude is not null)
            {
                LocationPlaceId ??= resolved.PlaceId;
                return (resolved.Latitude.Value, resolved.Longitude.Value);
            }
        }

        return null;
    }

    private void CancelAndClearMapPreview()
    {
        if (_mapCts is not null)
        {
            _mapCts.Cancel();
            _mapCts.Dispose();
            _mapCts = null;
        }

        HasStaticMapImage = false;
        HasTileMapPreview = false;

        StaticMapBitmap?.Dispose();
        StaticMapBitmap = null;

        DisposeTile(Tile00); Tile00 = null;
        DisposeTile(Tile01); Tile01 = null;
        DisposeTile(Tile02); Tile02 = null;
        DisposeTile(Tile10); Tile10 = null;
        DisposeTile(Tile11); Tile11 = null;
        DisposeTile(Tile12); Tile12 = null;
        DisposeTile(Tile20); Tile20 = null;
        DisposeTile(Tile21); Tile21 = null;
        DisposeTile(Tile22); Tile22 = null;
    }

    private static void DisposeTile(Bitmap? bitmap) => bitmap?.Dispose();
}
