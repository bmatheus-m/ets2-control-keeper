using System.Security.Cryptography;
using System.Text;

namespace Ets2ControlKeeper.Core.Utilities;

/// <summary>
/// Leitura e escrita de texto com preservação de BOM/quebras de linha e escrita atômica.
/// </summary>
public static class TextFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static bool HasUtf8Bom(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> bom = stackalloc byte[3];
        int read = stream.Read(bom);
        return read == 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF;
    }

    /// <summary>Lê texto UTF-8 estrito, sem incluir o BOM no texto retornado.</summary>
    public static string ReadText(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
    }

    public static byte[] ReadBytes(string path) => File.ReadAllBytes(path);

    public static string? TryComputeSha256(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Escreve UTF-8 sem BOM de forma atômica (arquivo temporário + substituição).</summary>
    public static void WriteTextAtomic(string path, string text, bool emitBom = false)
    {
        byte[] content = StrictUtf8.GetBytes(text);
        if (emitBom)
        {
            byte[] withBom = new byte[content.Length + 3];
            withBom[0] = 0xEF;
            withBom[1] = 0xBB;
            withBom[2] = 0xBF;
            Buffer.BlockCopy(content, 0, withBom, 3, content.Length);
            content = withBom;
        }

        WriteBytesAtomic(path, content);
    }

    public static void WriteBytesAtomic(string path, byte[] content)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new IOException($"Caminho inválido: {path}");
        }

        Directory.CreateDirectory(directory);
        string tempPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 8192,
                       FileOptions.WriteThrough))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                File.Replace(tempPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // melhor esforço na limpeza do temporário
                }
            }
        }
    }

    public static string DetectNewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    public static string NormalizeToNewLine(string text, string newLine)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return newLine == "\n" ? normalized : normalized.Replace("\n", newLine, StringComparison.Ordinal);
    }
}
