using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace FanControl.Core.Configuration;

/// <summary>Loads and saves NBFC XML configs (root element <c>FanControlConfigV2</c>).</summary>
public static class NbfcConfigLoader
{
    private static readonly XmlSerializer Serializer = new(typeof(FanControlConfigV2));

    public static FanControlConfigV2 Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    public static FanControlConfigV2 Load(Stream stream)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(stream, settings);
        try
        {
            return (FanControlConfigV2)Serializer.Deserialize(reader)!;
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException($"Not a valid NBFC config: {ex.InnerException?.Message ?? ex.Message}", ex);
        }
    }

    /// <summary>Writes the config in NBFC's format, atomically (temp file + rename).</summary>
    public static void Save(FanControlConfigV2 config, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using (var writer = XmlWriter.Create(temp, settings))
            Serializer.Serialize(writer, config);
        File.Move(temp, path, overwrite: true);
    }
}
