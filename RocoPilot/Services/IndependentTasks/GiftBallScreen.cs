using System.Text;
using System.Text.RegularExpressions;
using RocoPilot.Contracts.Services.ImageMatching;
using RocoPilot.Models.Capture;
using RocoPilot.Models.ImageMatching;
using RocoPilot.Models.Recognition;
using RocoPilot.Services.TextRecognition.Backends;

namespace RocoPilot.Services.IndependentTasks;

internal sealed class GiftBallScreen(CapturedFrame frame, CaptureTargetWindow window,
    IImageMatchingService images, OnnxOcrSingleLineTextRecognitionBackend ocr)
{
    public DailyTaskScreen Screen { get; } = new(frame, window, images);

    public async Task<bool> IsWorldAsync(CancellationToken token) => await Screen.World(token) is not null;

    public Task<ImageMatchResult?> MenuAsync(CancellationToken token) =>
        Find("menu-esc", 1790, 65, 1960, 144, RecognitionAnchor.TopRight, token);

    public async Task<bool> IsFavoritesAsync(CancellationToken token) =>
        await Find("favorite", 1170, 425, 1400, 511, RecognitionAnchor.TopRight, token) is not null;

    public Task<ImageMatchResult?> ActionAsync(bool active, CancellationToken token) =>
        Find(active ? "active" : "action", 1170, 92, 1875, 376, RecognitionAnchor.TopRight, token);

    public async Task<string?> ShortcutAsync(ImageMatchResult action, CancellationToken token)
    {
        var x = action.X + action.Width / 2d;
        var y = action.Y + action.Height / 2d + 87 * Screen.Scale;
        var left = Math.Max(0, (int)Math.Round(x - 23 * Screen.Scale));
        var top = Math.Max(0, (int)Math.Round(y - 14 * Screen.Scale));
        var right = Math.Min(frame.Width, (int)Math.Round(x + 23 * Screen.Scale));
        var bottom = Math.Min(frame.Height, (int)Math.Round(y + 14 * Screen.Scale));
        var text = await ReadAsync(new RecognitionRegion { X = left, Y = top, Width = right - left, Height = bottom - top }, token);
        return Regex.IsMatch(text, "^F(?:[1-9]|10)$", RegexOptions.IgnoreCase) ? text.ToUpperInvariant() : null;
    }

    public async Task<ImageMatchResult?> OfferAsync(CancellationToken token)
    {
        if (await IsConfirmationAsync(token)
            || await Find("bag", 75, 0, 365, 113, RecognitionAnchor.TopLeft, token, .84) is null) return null;
        return await Find("offer", 1480, 1045, 1780, 1120, RecognitionAnchor.BottomRight, token);
    }

    public async Task<bool> IsConfirmationAsync(CancellationToken token) =>
        await Find("confirm-title", 870, 375, 1190, 470, RecognitionAnchor.Center, token) is not null;

    public Task<ImageMatchResult?> ConfirmButtonAsync(CancellationToken token) =>
        Find("confirm-button", 1080, 900, 1325, 990, RecognitionAnchor.Center, token);

    public Task<ImageMatchResult?> AdjustQuantityAsync(int current, int target, CancellationToken token) => target switch
    {
        50 => Find("maximum", 1834, 973, 1915, 1054, RecognitionAnchor.BottomRight, token),
        _ when current < target => Find("increase", 1760, 973, 1850, 1054, RecognitionAnchor.BottomRight, token),
        _ => Find("decrease", 1340, 973, 1430, 1054, RecognitionAnchor.BottomRight, token)
    };

    public async Task<int?> QuantityAsync(bool confirmation, CancellationToken token)
    {
        var region = confirmation
            ? Screen.Region(1011, 648, 1092, 683, RecognitionAnchor.Center)
            : Screen.Region(1520, 947, 1710, 985, RecognitionAnchor.BottomRight);
        var text = await ReadAsync(region, token);
        var number = Regex.Match(text, "[0-9]+$");
        return number.Success && int.TryParse(number.Value, out var value) && value is >= 1 and <= 50 ? value : null;
    }

    public async Task<string?> BallNameAsync(CancellationToken token)
    {
        var text = await ReadAsync(Screen.Region(1342, 140, 1615, 194, RecognitionAnchor.TopRight), token);
        return text.EndsWith('球') ? text : null;
    }

    public (bool Exists, bool Selected, int X, int Y) Slot(int number)
    {
        var index = number - 1;
        var x = (int)Math.Round(335 + index % 6 * 158.5);
        var y = 213 + index / 6 * 161;
        var position = Screen.Region(x, y, x + 1, y + 1, RecognitionAnchor.TopLeft);
        var patch = Screen.Region(x + 23, y - 54, x + 43, y - 44, RecognitionAnchor.TopLeft);
        var cream = 0;
        var violet = 0;
        for (var row = patch.Y; row < patch.Y + patch.Height; row++)
        {
            for (var column = patch.X; column < patch.X + patch.Width; column++)
            {
                var offset = (row * frame.Width + column) * 4;
                var b = frame.Pixels[offset];
                var g = frame.Pixels[offset + 1];
                var r = frame.Pixels[offset + 2];
                if (r >= 230 && r - g is >= 2 and <= 14 && g - b is >= 6 and <= 24) cream++;
                if (b >= 130 && b - r >= 40 && r - g >= 12 && g < 120) violet++;
            }
        }

        var threshold = patch.Width * patch.Height * .70;
        var selected = violet > threshold;
        return (selected || cream > threshold, selected, Screen.ClientX(position.X), Screen.ClientY(position.Y));
    }

    private Task<ImageMatchResult?> Find(string name, int left, int top, int right, int bottom,
        RecognitionAnchor anchor, CancellationToken token, double threshold = .88) =>
        Screen.Find($"gift-ball/{name}", left, top, right, bottom, token, threshold, anchor: anchor,
            algorithm: ImageMatchAlgorithm.OpenCvCCoeffNormalized);

    private async Task<string> ReadAsync(RecognitionRegion region, CancellationToken token)
    {
        if (region.Width <= 0 || region.Height <= 0) return string.Empty;
        var result = await ocr.RecognizeAsync(frame, region, token);
        return string.Concat(result.Text.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));
    }
}
