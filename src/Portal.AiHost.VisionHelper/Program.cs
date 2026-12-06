using System.Text.Json.Nodes;
using Portal.AiHost.VisionHelper;

// portal-vision: runs ONNX models on tensors the host sends. Speaks the line protocol of VisionSession on stdin and stdout.
if (args.Length > 0 && args[0] is "--version" or "-v")
{
    Console.WriteLine("portal-vision 1");
    return 0;
}

// Parent death: the host puts this process in a Job Object, so it ends with the host. If stdin closes it ends too.
var input = new BufferedStream(Console.OpenStandardInput(), 1 << 16);
var output = Console.OpenStandardOutput();
var session = new VisionSession(input, output, OpenModel);
return session.Run();

static ITensorSession OpenModel(JsonObject req)
{
    var model = (string?)req["model"] ?? throw new ArgumentException("model is required.");
    if (!File.Exists(model))
    {
        throw new FileNotFoundException("The model file was not found.");
    }

    var device = DeviceChoice.Parse((string?)req["device"]);
    return OnnxTensorSession.Open(model, device, (int?)req["threads"] ?? 0);
}
