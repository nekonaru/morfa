// Reads source images with ImageMagick, handling the formats that need more than "open the file": camera RAW
// (LibRaw settings), layered PSD/PSB/XCF (one flattened picture instead of one file per layer) and Windows
// metafiles (rendered at the preset's DPI), APNG (Morfa's own reader composes the frames) and uncompressed DICOM
// (Morfa's own reader, as ImageMagick's Q8 build reads only 8-bit DICOM), FITS (Morfa's own reader, stretched and
// debayered as the preset says) and the photo of an iPhone LIVP. Used by every engine that takes a raster image as input.

using System.Buffers.Binary;
using ImageMagick;
using ImageMagick.Formats;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Magick;

/// <summary>Opens images for conversion.</summary>
internal static class ImageReader
{
    /// <summary>Smallest density metafiles are rendered at, so EMF/WMF output is never blurry.</summary>
    private const int MinimumMetafileDpi = 150;

    /// <summary>
    /// Reads <paramref name="path"/> as format <paramref name="formatId"/>. Layered formats come back as a single,
    /// flattened image; other multi-frame formats (TIFF pages, GIF frames, ICO sizes) keep all frames.
    /// </summary>
    public static MagickImageCollection Read(string path, string formatId, Preset preset)
    {
        if (formatId == "apng")
            return Apng.Read(path);
        if (formatId == "dcm" && Dicom.TryRead(path) is { } scan)
            return scan;
        if (formatId == "livp")
            return ReadLivePhoto(path, preset);
        if (formatId == "fits")
            return [FitsRendering.ToMagick(Fits.Read(path), preset.Image.FitsDebayer)];
        if (formatId == "kra")
            return ReadKra(path);
        if (formatId == "hgt")
            return [ReadHgt(path)];
        if (formatId == "ani")
            return AniCursor.Read(File.ReadAllBytes(path));
        if (formatId == "vtf")
            return VtfImage.Read(path);
        if (formatId == "blp")
            return BlpImage.Read(path);
        if (formatId == "pdn")
            return PaintNetImage.Read(path);

        var images = new MagickImageCollection();
        var settings = Settings(formatId, preset);
        try
        {
            images.Read(path, settings);
        }
        catch (MagickException ex) when (formatId == "dcm")
        {
            images.Dispose();
            throw new InvalidOperationException(
                "This DICOM image is compressed in a way Morfa can't read (more than 8 bits per sample, or an unusual " +
                "compression). Export it uncompressed from the viewing software and try again. (" + ex.Message + ")", ex);
        }
        catch (MagickException ex) when (formatId == "xcf")
        {
            images.Dispose();
            throw new InvalidOperationException(
                "This GIMP file can't be read. Morfa reads 8-bit XCF files saved without \"better but slower compression\"; " +
                "in GIMP, export the picture as PNG or PSD instead. (" + ex.Message + ")", ex);
        }
        catch
        {
            images.Dispose();
            throw;
        }

        // The metafile was rendered at this density, but ImageMagick doesn't record it on the image: without it,
        // an EMF placed in a PDF would come out at 96 dpi instead of its real size.
        if (formatId is "emf" or "wmf" && settings.Density is { } density)
        {
            foreach (var image in images)
                image.Density = density;
        }

        // A MIFF palette image keeps its transparency per pixel while its palette says opaque, so writers that store a
        // palette (PNG) would lose it: make it direct colour with the pixels' own alpha.
        if (formatId == "miff")
        {
            foreach (var image in images.Where(i => i.ClassType == ClassType.Pseudo && i.HasAlpha))
            {
                byte[] rgba;
                using (var pixels = image.GetPixels())
                    rgba = pixels.ToByteArray(PixelMapping.RGBA)!;
                image.ClassType = ClassType.Direct;
                image.ImportPixels(rgba, new PixelImportSettings(image.Width, image.Height, StorageType.Char, PixelMapping.RGBA));
            }
        }

        if (formatId == "xcf" && images.Count > 0)
        {
            var flat = FlattenXcf(images, XcfCanvasSize(path));
            images.Dispose();
            return [flat];
        }
        return images;
    }

    /// <summary>The photo (JPEG or HEIC) of a LIVP, read from the package without unpacking it.</summary>
    private static MagickImageCollection ReadLivePhoto(string path, Preset preset)
    {
        var (data, format) = Media.LivePhotoSource.ReadStill(path);
        var settings = Settings(format, preset);
        settings.Format = ImageEncoder.ToMagickFormat(format);
        var images = new MagickImageCollection();
        try
        {
            images.Read(data, settings);
            return images;
        }
        catch
        {
            images.Dispose();
            throw;
        }
    }

    /// <summary>Read settings per source format.</summary>
    internal static MagickReadSettings Settings(string formatId, Preset preset)
    {
        var settings = new MagickReadSettings();
        if (ImageEncoder.ExplicitCoder.Contains(formatId))
            settings.Format = ImageEncoder.ToMagickFormat(formatId);
        switch (formatId)
        {
            case "raw":
                // LibRaw decodes every camera format; forcing the DNG coder also covers extensions ImageMagick doesn't
                // register (.srw) and ".raw", which ImageMagick would otherwise read as headerless pixel data.
                // LibRaw doesn't rotate (ImageMagick records the orientation), so ApplyOptions' AutoOrient turns it.
                settings.Format = MagickFormat.Dng;
                settings.SetDefines(new DngReadDefines
                {
                    UseCameraWhiteBalance = true,
                    UseAutoWhiteBalance = false,
                    OutputColor = DngOutputColor.SRGB,
                    InterpolationQuality = DngInterpolation.Ahd,
                    DisableAutoBrightness = false,
                });
                break;
            case "psd":
            case "psb":
                // Frame 0 is Photoshop's composite of all visible layers (ImageMagick builds it from the layers when a
                // file was saved without "maximize compatibility"); asking for that frame only skips decoding layers.
                settings.FrameIndex = 0;
                settings.FrameCount = 1;
                break;
            case "emf":
            case "wmf":
                var dpi = Math.Max(MinimumMetafileDpi, Math.Clamp(preset.Pdf.RenderDpi, 36, 1200));
                settings.Density = new Density(dpi, dpi, DensityUnit.PixelsPerInch);
                settings.BackgroundColor = MagickColors.Transparent;
                break;
        }
        return settings;
    }

    /// <summary>
    /// Composites GIMP layers onto a canvas of the document's size. ImageMagick returns the layers bottom-up with
    /// their offsets, blend mode as compose operator and hidden layers marked <see cref="CompositeOperator.No"/>, but
    /// not the canvas size, which comes from the file header.
    /// </summary>
    private static MagickImage FlattenXcf(MagickImageCollection layers, (uint Width, uint Height)? canvasSize)
    {
        var (width, height) = canvasSize ?? (layers[0].Page.Width is > 0 ? layers[0].Page.Width : layers[0].Width,
                                             layers[0].Page.Height is > 0 ? layers[0].Page.Height : layers[0].Height);
        var canvas = new MagickImage(MagickColors.Transparent, width, height);
        foreach (var layer in layers)
        {
            if (layer.Compose == CompositeOperator.No)
                continue; // hidden layer
            var compose = layer.Compose == CompositeOperator.Undefined ? CompositeOperator.Over : layer.Compose;
            canvas.Composite(layer, layer.Page.X, layer.Page.Y, compose);
        }
        canvas.Page = new MagickGeometry(0, 0, width, height);
        if (layers[0].ColorType is ColorType.Grayscale or ColorType.GrayscaleAlpha)
            canvas.ColorType = ColorType.GrayscaleAlpha;
        return canvas;
    }

    /// <summary>Width and height of an XCF document ("gimp xcf " magic, version, NUL, then two big-endian uint32).</summary>
    /// <summary>The merged picture of a Krita document (a ZIP): its merged image, else its preview.</summary>
    private static MagickImageCollection ReadKra(string path)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        var entry = zip.GetEntry("mergedimage.png") ?? zip.GetEntry("preview.png")
            ?? throw new InvalidDataException("This Krita document has no merged picture to convert.");
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        var images = new MagickImageCollection();
        try
        {
            images.Read(memory, MagickFormat.Png);
        }
        catch
        {
            images.Dispose();
            throw;
        }
        return images;
    }

    /// <summary>An SRTM tile: a square grid of big-endian 16-bit metres, drawn as a gray relief with voids at the bottom.</summary>
    private static MagickImage ReadHgt(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var samples = bytes.Length / 2;
        var side = (int)Math.Sqrt(samples);
        if (bytes.Length % 2 != 0 || side * side != samples || side < 2)
            throw new InvalidDataException("This SRTM tile is damaged: its size is not a square grid of 16-bit heights.");
        var heights = new short[samples];
        int min = short.MaxValue, max = short.MinValue;
        for (var i = 0; i < samples; i++)
        {
            var value = System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(bytes.AsSpan(i * 2, 2));
            if (value <= -32768)
                value = short.MinValue; // voids (no data) stay at the bottom of the scale
            heights[i] = value;
            if (value > short.MinValue)
            {
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
        }
        if (min == short.MaxValue)
            min = max = 0;
        var span = Math.Max(1, max - min);
        var colours = new byte[samples * 4];
        for (var i = 0; i < samples; i++)
        {
            var level = (byte)(heights[i] <= short.MinValue ? 0 : (heights[i] - min) * 255 / span);
            colours[i * 4] = colours[i * 4 + 1] = colours[i * 4 + 2] = level;
            colours[i * 4 + 3] = 255;
        }
        return new MagickImage(colours, new PixelReadSettings((uint)side, (uint)side, StorageType.Char, PixelMapping.RGBA));
    }

    internal static (uint Width, uint Height)? XcfCanvasSize(string path)
    {
        Span<byte> header = stackalloc byte[22];
        using var stream = File.OpenRead(path);
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
            || !header[..9].SequenceEqual("gimp xcf "u8))
            return null;
        var width = BinaryPrimitives.ReadUInt32BigEndian(header[14..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(header[18..]);
        return width is > 0 and <= 524_288 && height is > 0 and <= 524_288 ? (width, height) : null;
    }
}
