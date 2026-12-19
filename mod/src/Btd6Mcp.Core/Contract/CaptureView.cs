using System.Collections.Generic;

namespace Btd6Mcp.Core.Contract;

/// <summary>
/// What a settled <see cref="Primitive.Capture"/> receipt carries (ADR 0008): the frame as JPEG and
/// pairs of World Position and pixel, from which AffineFit computes the world-to-pixel transform.
/// </summary>
/// <param name="Width">Image width in pixels.</param>
/// <param name="Height">Image height in pixels.</param>
/// <param name="JpegBase64">The JPEG bytes, base64.</param>
/// <param name="Samples">World Position to pixel pairs, in the coordinates of the encoded image.</param>
public sealed record CaptureView(int Width, int Height, string JpegBase64, IReadOnlyList<PixelSample> Samples);

/// <summary>
/// One World Position and where it appears in the captured image. Pixel coordinates are image
/// coordinates as encoded: origin top-left, x right, y down. Any flip between Unity's bottom-left
/// screen origin and the image is already applied by the mod.
/// </summary>
public sealed record PixelSample(WorldPosition World, double Px, double Py);
