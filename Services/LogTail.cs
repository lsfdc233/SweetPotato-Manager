// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Text;

namespace SweetPotatoManager.Services;

internal static class LogTail
{
    internal const int Preview = 6000;
    internal const int Expanded = 60000;

    internal static (string Text, bool Truncated) Read(string path, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            // 直接从文件末尾取样。最多 4 字节一个字符，避免在 UTF-8 续字节中间开始解码。
            var buffer = new byte[(int)Math.Min(length, checked(limit * 4 + 4))];
            stream.Position = length - buffer.Length;
            var size = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            int start = 0;
            while (start < size && (buffer[start] & 0xc0) == 0x80) start++;
            var text = Encoding.UTF8.GetString(buffer, start, size - start).TrimStart('\uFEFF');
            int offset = Math.Max(0, text.Length - limit);
            if (offset > 0 && char.IsLowSurrogate(text[offset])) offset++;
            return (text[offset..], offset > 0 || length > buffer.Length);
        }
        catch (FileNotFoundException) { return ("", false); }
        catch (DirectoryNotFoundException) { return ("", false); }
    }
}
