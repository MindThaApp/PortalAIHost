using Portal.AiHost.Engine.Vision;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>YuNet decoding with synthetic tensors, alignment math, quality parts and the embedding wire form.</summary>
public sealed class FaceMathTests
{
    /// <summary>Empty YuNet outputs for a 640 x 640 input; <paramref name="fill"/> may set cells.</summary>
    private static Dictionary<string, float[]> Outputs(int inW = 640, int inH = 640)
    {
        var d = new Dictionary<string, float[]>();
        foreach (var s in YuNet.Strides)
        {
            var n = (inW / s) * (inH / s);
            d["cls_" + s] = new float[n];
            d["obj_" + s] = new float[n];
            d["bbox_" + s] = new float[n * 4];
            d["kps_" + s] = new float[n * 10];
        }

        return d;
    }

    private static void Put(Dictionary<string, float[]> o, int stride, int row, int col, float cls, float obj, float[] bbox, float[] kps, int inW = 640)
    {
        var idx = row * (inW / stride) + col;
        o["cls_" + stride][idx] = cls;
        o["obj_" + stride][idx] = obj;
        bbox.CopyTo(o["bbox_" + stride], idx * 4);
        kps.CopyTo(o["kps_" + stride], idx * 10);
    }

    [Fact]
    public void YuNet_decodes_box_landmarks_and_score_like_opencv()
    {
        var o = Outputs();
        // Stride 16, row 10, col 20: centre (20 + 0.5, 10 + 0.25) * 16 = (328, 164), size e^1 * 16 and e^0.5 * 16.
        Put(o, 16, 10, 20, 0.81f, 1f, [0.5f, 0.25f, 1f, 0.5f], [0, 0, 1, 0, 0.5f, 1, 0, 2, 1, 2]);
        var face = Assert.Single(YuNet.Decode(o, 640, 640));
        Assert.Equal(0.9f, face.Score, 4);
        var w = MathF.Exp(1) * 16;
        var h = MathF.Exp(0.5f) * 16;
        Assert.Equal(328 - w / 2, face.X, 3);
        Assert.Equal(164 - h / 2, face.Y, 3);
        Assert.Equal(w, face.W, 3);
        Assert.Equal(h, face.H, 3);
        Assert.Equal([320, 160, 336, 160, 328, 176, 320, 192, 336, 192], face.Landmarks);
    }

    [Fact]
    public void YuNet_drops_low_scores_clamps_inputs_and_suppresses_overlaps()
    {
        var o = Outputs();
        Put(o, 8, 5, 5, 0.4f, 0.4f, [0, 0, 1, 1], new float[10]); // sqrt(0.16) = 0.4: dropped.
        Put(o, 32, 3, 3, 1.5f, 1f, [0, 0, 1, 1], new float[10]); // Clamped to 1.
        Put(o, 32, 3, 4, 0.81f, 1f, [-1f, 0, 1, 1], new float[10]); // Same box as above, score 0.9: suppressed.
        Put(o, 32, 10, 10, 0.64f, 1f, [0, 0, 1, 1], new float[10]); // Far away, 0.8: kept.
        var faces = YuNet.Decode(o, 640, 640);
        Assert.Equal(2, faces.Count);
        Assert.Equal(1f, faces[0].Score);
        Assert.Equal(0.8f, faces[1].Score, 4);
    }

    [Fact]
    public void YuNet_missing_outputs_are_refused()
    {
        var o = Outputs();
        o.Remove("kps_32");
        Assert.Throws<InvalidDataException>(() => YuNet.Decode(o, 640, 640));
    }

    [Fact]
    public void YuNet_input_is_bgr_0_255_fitted_without_stretching_and_padded_with_zeros()
    {
        var img = RgbImage.Create(64, 32);
        for (var i = 0; i < img.Rgb.Length; i += 3)
        {
            img.Rgb[i] = 10;
            img.Rgb[i + 1] = 20;
            img.Rgb[i + 2] = 30;
        }

        var t = YuNet.Prepare(img, 128, 128, out var scale);
        Assert.Equal(2f, scale);
        const int plane = 128 * 128;
        Assert.Equal(30f, t[0], 3); // B plane first.
        Assert.Equal(20f, t[plane], 3);
        Assert.Equal(10f, t[2 * plane], 3);
        Assert.Equal(30f, t[63 * 128 + 127], 3); // Last row of the picture.
        Assert.Equal(0f, t[64 * 128]); // Padding below.
    }

    [Fact]
    public void Similarity_maps_template_landmarks_back_exactly()
    {
        // Template rotated by 30 degrees, scaled by 2.5 and moved: the fitted transform must undo it.
        var angle = Math.PI / 6;
        var src = new float[10];
        for (var i = 0; i < 5; i++)
        {
            var x = FaceAlign.Template[2 * i];
            var y = FaceAlign.Template[2 * i + 1];
            src[2 * i] = (float)(2.5 * (Math.Cos(angle) * x - Math.Sin(angle) * y) + 300);
            src[2 * i + 1] = (float)(2.5 * (Math.Sin(angle) * x + Math.Cos(angle) * y) + 120);
        }

        var m = FaceAlign.Similarity(src, FaceAlign.Template);
        for (var i = 0; i < 5; i++)
        {
            var (x, y) = m.Apply(src[2 * i], src[2 * i + 1]);
            Assert.Equal(FaceAlign.Template[2 * i], x, 1e-3);
            Assert.Equal(FaceAlign.Template[2 * i + 1], y, 1e-3);
        }

        Assert.Equal(1 / 2.5, Math.Sqrt(m.A * m.A + m.D * m.D), 6); // Scale.
        Assert.Equal(m.A, m.E, 9); // No reflection, no shear.
        Assert.Equal(-m.B, m.D, 9);
        var inv = m.Invert();
        var (bx, by) = inv.Apply(FaceAlign.Template[0], FaceAlign.Template[1]);
        Assert.Equal(src[0], bx, 1e-3);
        Assert.Equal(src[1], by, 1e-3);
    }

    [Fact]
    public void Crop_of_a_picture_whose_landmarks_are_the_template_is_the_picture_itself()
    {
        var img = RgbImage.Create(112, 112);
        for (var i = 0; i < img.Rgb.Length; i++)
        {
            img.Rgb[i] = (byte)(i * 7 % 251);
        }

        var crop = FaceAlign.Crop(img, FaceAlign.Template.Select(v => (float)v).ToArray());
        Assert.Equal(img.Rgb, crop.Rgb);
        var input = FaceAlign.ToSFaceInput(crop);
        Assert.Equal(img.Rgb[0], input[0]); // R plane first (OpenCV swaps BGR to RGB for SFace).
        Assert.Equal(img.Rgb[1], input[112 * 112]);
        Assert.Equal(img.Rgb[2], input[2 * 112 * 112]);
    }

    [Fact]
    public void L2_normalise_and_base64_float32_round_trip()
    {
        var v = FaceVectors.L2Normalise([3f, 4f]);
        Assert.Equal([0.6f, 0.8f], v);
        Assert.Equal([0f, 0f], FaceVectors.L2Normalise([0f, 0f]));
        var r = new Random(5);
        var big = FaceVectors.L2Normalise([.. Enumerable.Range(0, 128).Select(_ => (float)r.NextDouble() - 0.5f)]);
        Assert.Equal(1.0, Math.Sqrt(big.Sum(x => (double)x * x)), 5);
        var text = FaceVectors.ToBase64(big);
        Assert.Equal(128 * 4, Convert.FromBase64String(text).Length);
        Assert.Equal(big, FaceVectors.FromBase64(text));
        Assert.Equal("AACAPw==", FaceVectors.ToBase64([1f])); // Little-endian 1.0f = 00 00 80 3F.
        Assert.Throws<FormatException>(() => FaceVectors.FromBase64("AAA="));
    }

    [Fact]
    public void Quality_parts_behave()
    {
        var template = FaceAlign.Template.Select(v => (float)v).ToArray();
        Assert.Equal(1f, FaceQuality.Frontal(template), 1);
        var turned = (float[])template.Clone();
        turned[4] += 30; // Nose far to one side.
        Assert.Equal(0f, FaceQuality.Frontal(turned));

        var flat = RgbImage.Create(112, 112);
        Assert.Equal(0, FaceQuality.LaplacianVariance(flat));
        var checker = RgbImage.Create(112, 112);
        for (var y = 0; y < 112; y++)
        {
            for (var x = 0; x < 112; x++)
            {
                var v = (byte)((x + y) % 2 * 255);
                checker.Rgb[(y * 112 + x) * 3] = checker.Rgb[(y * 112 + x) * 3 + 1] = checker.Rgb[(y * 112 + x) * 3 + 2] = v;
            }
        }

        Assert.True(FaceQuality.LaplacianVariance(checker) > 1000);
        var good = FaceQuality.Score(0.95f, 150, checker, template);
        Assert.InRange(good, 0.85f, 1f);
        Assert.Equal(0f, FaceQuality.Score(0.95f, 20, checker, template)); // Too small.
        Assert.True(FaceQuality.Score(0.72f, 150, checker, template) < good);
        Assert.Equal(0f, FaceQuality.Score(0.95f, 150, flat, template));
    }
}
