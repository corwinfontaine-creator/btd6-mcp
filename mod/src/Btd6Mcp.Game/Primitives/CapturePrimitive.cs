using System;
using System.Collections;
using System.Collections.Generic;
using Btd6Mcp.Core.Contract;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using MelonLoader;
using UnityEngine;

namespace Btd6Mcp.Game.World;

/// <summary>
/// <c>Capture(samplePoints)</c> (ADR 0008): at the end of the frame, the game's back buffer via
/// <c>ScreenCapture.CaptureScreenshotAsTexture</c> (the primary path proven live, research 07:
/// right side up, HUD included), encoded with <c>ImageConversion.EncodeToJPG</c>. During a
/// Match it also samples <c>InGame.GetWorldFromPointer</c> on a grid of screen points, so
/// AffineFit can map World Positions to pixels. Not an Action; it changes nothing.
/// </summary>
public sealed partial class GameWorld
{
    private const int JpegQuality = 85;
    private const long CaptureFrames = 120;

    private static IEnumerable<CapabilitySpec> CaptureNeeds()
    {
        yield return Spec(ProbeRunner.Prim(nameof(Primitive.Capture)),
            Need.OfStatic(typeof(ScreenCapture), nameof(ScreenCapture.CaptureScreenshotAsTexture), 0),
            Need.OfStatic(typeof(ImageConversion), nameof(ImageConversion.EncodeToJPG), 2),
            Need.Of<InGame>(nameof(InGame.GetWorldFromPointer), 1));
    }

    private Receipt Capture(Primitive.Capture p)
    {
        var receipt = _receipts.Open(Frame, (pending, frames) =>
            frames > CaptureFrames
                ? pending with { Status = ReceiptStatus.Rejected, Reason = RejectionReasons.Other, Raw = "capture did not complete" }
                : null);
        MelonCoroutines.Start(CaptureRoutine(receipt.Id, Math.Clamp(p.SamplePoints, 0, 400)));
        return receipt;
    }

    private IEnumerator CaptureRoutine(string receiptId, int samplePoints)
    {
        yield return new WaitForEndOfFrame();

        Texture2D? tex = null;
        try
        {
            tex = ScreenCapture.CaptureScreenshotAsTexture();
            var width = tex.width;
            var height = tex.height;
            var jpeg = ImageConversion.EncodeToJPG(tex, JpegQuality);
            var bytes = jpeg == null ? Array.Empty<byte>() : (byte[])jpeg;
            var samples = SampleWorld(samplePoints, width, height);
            _receipts.Close(receiptId, new Receipt(receiptId, ReceiptStatus.Accepted,
                Capture: new CaptureView(Convert.ToBase64String(bytes), width, height, samples)));
        }
        catch (Exception e)
        {
            _receipts.Reject(receiptId, RejectionReasons.Other, e.GetType().Name + ": " + e.Message);
        }
        finally
        {
            if (tex != null) UnityEngine.Object.Destroy(tex);
        }
    }

    /// <summary>
    /// World Positions under a grid of screen points between 10 % and 90 % of each axis. Samples
    /// are Unity screen points scaled to the image's size, origin BOTTOM-left as
    /// <c>Camera.WorldToScreenPoint</c> and <c>GetWorldFromPointer</c> use them (the Contract's
    /// <see cref="SamplePair"/>). Core's AffineFit flips them to the image's top-left origin.
    /// </summary>
    private static List<SamplePair> SampleWorld(int count, int imageWidth, int imageHeight)
    {
        var samples = new List<SamplePair>();
        var inGame = InGame.instance;
        if (count <= 0 || inGame == null || inGame.bridge == null) return samples;

        var side = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(count)));
        var sw = (double)Screen.width;
        var sh = (double)Screen.height;
        if (sw <= 0 || sh <= 0) return samples;
        var sx = imageWidth / sw;
        var sy = imageHeight / sh;

        for (var i = 0; i < side && samples.Count < count; i++)
        for (var j = 0; j < side && samples.Count < count; j++)
        {
            var screenX = sw * (0.1 + 0.8 * i / (side - 1));
            var screenY = sh * (0.1 + 0.8 * j / (side - 1));
            var world = inGame.GetWorldFromPointer(new Vector2((float)screenX, (float)screenY));
            samples.Add(new SamplePair(
                new WorldPosition(GameAccess.Round2(world.x), GameAccess.Round2(world.y)),
                Math.Round(screenX * sx, 1),
                Math.Round(screenY * sy, 1)));
        }
        return samples;
    }
}
