using ModelContextProtocol;
using SkiaSharp;

namespace DesignReviewMcp;

public record Picture(string Role, int Width, int Height, int? ViewportWidth, string Mime, string Data);

public record Screenshot(string? Path = null, string? Base64 = null, int? ViewportWidth = null)
{
    private const int MaxBytes = 12 * 1024 * 1024;
    private const long MaxPixels = 32_000_000;

    public async Task<Picture> Read(string role, CancellationToken ct)
    {
        if ((Path == null) == (Base64 == null) || ViewportWidth is <= 0)
        {
            throw new McpException("Provide exactly one of path or base64 and an optional positive viewportWidth.");
        }

        var data = Path != null
            ? await ReadFile(Path, role, ct)
            : DecodeBase64(Base64!, role);

        return Decode(data, role);
    }

    private static async Task<byte[]> ReadFile(string path, string role, CancellationToken ct)
    {
        if (!System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
        {
            throw new McpException("Supply an absolute local screenshot path.");
        }

        try
        {
            await using var stream = File.OpenRead(path);
            if (stream.Length > MaxBytes)
            {
                throw new McpException("Screenshot exceeds 12 MiB.");
            }

            var data = new byte[stream.Length];
            await stream.ReadExactlyAsync(data, ct);
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new McpException($"Cannot read {role}. Check path and permissions.");
        }
    }

    private static byte[] DecodeBase64(string raw, string role)
    {
        if (raw.StartsWith("data:image/"))
        {
            raw = raw[(raw.IndexOf(',') + 1)..];
        }

        if (raw.Length > MaxBytes * 4 / 3)
        {
            throw new McpException("Screenshot exceeds 12 MiB.");
        }

        try
        {
            return Convert.FromBase64String(raw);
        }
        catch (FormatException)
        {
            throw new McpException($"Invalid base64 for {role}.");
        }
    }

    private Picture Decode(byte[] data, string role)
    {
        using var codec = SKCodec.Create(new MemoryStream(data));

        var supported = codec?.EncodedFormat
            is SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp;
        if (codec == null || !supported || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            throw new McpException($"Use PNG, JPEG or WebP up to 32 megapixels for {role}.");
        }

        using var bitmap = new SKBitmap(codec.Info);
        if (codec.GetPixels(codec.Info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            throw new McpException($"Incomplete screenshot for {role}.");
        }

        return new(
            role,
            codec.Info.Width,
            codec.Info.Height,
            ViewportWidth,
            "image/" + codec.EncodedFormat.ToString().ToLowerInvariant(),
            Convert.ToBase64String(data));
    }
}
