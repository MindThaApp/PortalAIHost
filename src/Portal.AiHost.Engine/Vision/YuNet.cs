namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// One detected face: box (x, y, width, height), the detector score and five landmarks in the order right eye, left eye,
/// nose tip, right mouth corner, left mouth corner (the subject's right is on the left of the picture).
/// </summary>
public sealed record DetectedFace(float X, float Y, float W, float H, float Score, float[] Landmarks)
{
    public DetectedFace Scaled(float factor) =>
        new(X * factor, Y * factor, W * factor, H * factor, Score, [.. Landmarks.Select(v => v * factor)]);
}

/// <summary>
/// The YuNet face detector (opencv_zoo face_detection_yunet_2023mar): input preparation and output decoding, written
/// to match OpenCV's FaceDetectorYN. The input is NCHW float BGR in 0-255 (no mean, no scaling), padded with zeros at
/// the bottom and right. The 12 outputs are cls/obj/bbox/kps at strides 8, 16 and 32; a face's score is
/// sqrt(cls x obj) with both clamped to 0-1; boxes and landmarks are offsets in grid cells times the stride.
/// </summary>
public static class YuNet
{
    public static readonly int[] Strides = [8, 16, 32];

    /// <summary>
    /// Fits the picture into a <paramref name="inW"/> x <paramref name="inH"/> input without changing its shape: it is
    /// resized by one factor (returned in <paramref name="scale"/>) and the rest is padding. Detections divided by
    /// <paramref name="scale"/> are in picture pixels.
    /// </summary>
    public static float[] Prepare(RgbImage img, int inW, int inH, out float scale)
    {
        ArgumentNullException.ThrowIfNull(img);
        scale = Math.Min((float)inW / img.Width, (float)inH / img.Height);
        var w = Math.Clamp((int)MathF.Round(img.Width * scale), 1, inW);
        var h = Math.Clamp((int)MathF.Round(img.Height * scale), 1, inH);
        var plane = inW * inH;
        var t = new float[3 * plane];
        var sx = (float)img.Width / w;
        var sy = (float)img.Height / h;
        for (var y = 0; y < h; y++)
        {
            var fy = (y + 0.5f) * sy - 0.5f;
            for (var x = 0; x < w; x++)
            {
                var fx = (x + 0.5f) * sx - 0.5f;
                var d = y * inW + x;
                t[d] = img.SampleClamped(fx, fy, 2); // B
                t[plane + d] = img.SampleClamped(fx, fy, 1); // G
                t[2 * plane + d] = img.SampleClamped(fx, fy, 0); // R
            }
        }

        return t;
    }

    /// <summary>
    /// Decodes the 12 outputs, given by name (cls_8 ... kps_32), for an input of <paramref name="inW"/> x <paramref name="inH"/>.
    /// Faces below <paramref name="scoreThreshold"/> are dropped, then non-maximum suppression at <paramref name="nmsThreshold"/>
    /// keeps the best of overlapping boxes. Coordinates are in input pixels, best score first.
    /// </summary>
    public static List<DetectedFace> Decode(IReadOnlyDictionary<string, float[]> outputs, int inW, int inH,
        float scoreThreshold = 0.7f, float nmsThreshold = 0.3f, int topK = 5000)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        var faces = new List<DetectedFace>();
        foreach (var stride in Strides)
        {
            var cols = inW / stride;
            var rows = inH / stride;
            var cls = Get(outputs, "cls_" + stride, rows * cols);
            var obj = Get(outputs, "obj_" + stride, rows * cols);
            var bbox = Get(outputs, "bbox_" + stride, rows * cols * 4);
            var kps = Get(outputs, "kps_" + stride, rows * cols * 10);
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var idx = r * cols + c;
                    var score = MathF.Sqrt(Math.Clamp(cls[idx], 0f, 1f) * Math.Clamp(obj[idx], 0f, 1f));
                    if (score < scoreThreshold)
                    {
                        continue;
                    }

                    var cx = (c + bbox[idx * 4]) * stride;
                    var cy = (r + bbox[idx * 4 + 1]) * stride;
                    var w = MathF.Exp(bbox[idx * 4 + 2]) * stride;
                    var h = MathF.Exp(bbox[idx * 4 + 3]) * stride;
                    var lm = new float[10];
                    for (var n = 0; n < 5; n++)
                    {
                        lm[2 * n] = (kps[idx * 10 + 2 * n] + c) * stride;
                        lm[2 * n + 1] = (kps[idx * 10 + 2 * n + 1] + r) * stride;
                    }

                    faces.Add(new DetectedFace(cx - w / 2, cy - h / 2, w, h, score, lm));
                }
            }
        }

        return Nms(faces, nmsThreshold, topK);
    }

    private static float[] Get(IReadOnlyDictionary<string, float[]> outputs, string name, int need) =>
        outputs.TryGetValue(name, out var v) && v.Length >= need
            ? v
            : throw new InvalidDataException($"The detector output {name} is missing or too short.");

    /// <summary>Greedy non-maximum suppression: best score first, a box goes when its overlap (IoU) with a kept box is above the threshold.</summary>
    public static List<DetectedFace> Nms(List<DetectedFace> faces, float threshold, int topK = 5000)
    {
        var sorted = faces.OrderByDescending(f => f.Score).Take(topK).ToList();
        var keep = new List<DetectedFace>();
        foreach (var f in sorted)
        {
            if (keep.All(k => IoU(k, f) <= threshold))
            {
                keep.Add(f);
            }
        }

        return keep;
    }

    public static float IoU(DetectedFace a, DetectedFace b)
    {
        var x1 = Math.Max(a.X, b.X);
        var y1 = Math.Max(a.Y, b.Y);
        var x2 = Math.Min(a.X + a.W, b.X + b.W);
        var y2 = Math.Min(a.Y + a.H, b.Y + b.H);
        var inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
        var union = a.W * a.H + b.W * b.H - inter;
        return union <= 0 ? 0 : inter / union;
    }
}
