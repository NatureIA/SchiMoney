using SkiaSharp;

namespace Atlas.Services;

public static class ProfilePhotoService {
    public const int MaxUploadBytes=131072;
    public const int MaxStoredBytes=51200;

    // Browser crops to a small square first. The server independently decodes,
    // validates and re-encodes the pixels, never persisting uploaded file bytes.
    public static byte[]? Normalize(byte[] input) {
        if(input.Length==0||input.Length>MaxUploadBytes)return null;
        using var data=SKData.CreateCopy(input);
        using var codec=SKCodec.Create(data);
        if(codec is null||codec.Info.Width!=256||codec.Info.Height!=256||
           codec.FrameCount>1||
           codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            return null;
        using var bitmap=SKBitmap.Decode(codec);
        if(bitmap is null)return null;
        using var image=SKImage.FromBitmap(bitmap);
        foreach(var quality in new[]{82,70,55,40,25,10}) {
            using var encoded=image.Encode(SKEncodedImageFormat.Webp,quality);
            if(encoded is not null&&encoded.Size>0&&encoded.Size<=MaxStoredBytes)return encoded.ToArray();
        }
        return null;
    }
}
