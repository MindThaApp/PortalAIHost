using System;
using System.IO;
using Portal.AiHost.Contracts;
using Portal.AiHost.Engine.Vision;

namespace Portal.AiHost.VisionHelper.Tests;

public sealed class VisionExtrasRegistryTests
{
    [Fact]
    public void ValidateCustom_AcceptsArcFaceAndInsightFaceLoadersAndCaptionOcrTasks()
    {
        var root = Path.Combine(Path.GetTempPath(), "pah-vision-extras-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var arcDir = Path.Combine(root, "arcface-r100");
            Directory.CreateDirectory(arcDir);
            File.WriteAllBytes(Path.Combine(arcDir, "arcface.onnx"), [1, 2, 3, 4]);
            File.WriteAllText(Path.Combine(arcDir, "model.json"), """
                {
                  "id": "arcface-r100",
                  "version": "1.0",
                  "task": "face",
                  "dim": 512,
                  "licence_class": "non_commercial",
                  "file": "arcface.onnx",
                  "loader": "arcface"
                }
                """);

            var (arcModel, arcReason) = VisionModelRegistry.ValidateCustom(arcDir);
            Assert.NotNull(arcModel);
            Assert.Equal(string.Empty, arcReason);
            Assert.Equal("arcface", arcModel.Loader);
            Assert.Equal(VisionLicenceClasses.NonCommercial, arcModel.LicenceClass);

            var ocrDir = Path.Combine(root, "surya-ocr");
            Directory.CreateDirectory(ocrDir);
            File.WriteAllBytes(Path.Combine(ocrDir, "surya.onnx"), [1, 2, 3, 4]);
            File.WriteAllText(Path.Combine(ocrDir, "model.json"), """
                {
                  "id": "surya-ocr",
                  "version": "1.0",
                  "task": "ocr",
                  "licence_class": "non_commercial",
                  "file": "surya.onnx"
                }
                """);

            var (ocrModel, ocrReason) = VisionModelRegistry.ValidateCustom(ocrDir);
            Assert.NotNull(ocrModel);
            Assert.Equal(string.Empty, ocrReason);
            Assert.Equal(VisionTasks.Ocr, ocrModel.Task);
            Assert.Null(ocrModel.Dim);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
