// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Security.Cryptography;

namespace SweetPotatoManager.Services.Git;

/// <summary>
/// 在不缓存整个 pack 的前提下校验 PACK 末尾 20 字节 SHA-1：
/// 保留最后 20 字节作为 trailer，其余字节增量计算 SHA-1。
/// </summary>
public sealed class PackChecksumStream : Stream
{
    private readonly Stream _inner;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    private readonly byte[] _tail = new byte[20];
    private int _length;
    private readonly Action<long>? _progress;
    internal long Received { get; private set; }

    public PackChecksumStream(Stream inner, Action<long>? progress = null)
    {
        _inner = inner;
        _progress = progress;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        Accept(buffer.AsSpan(offset, read));
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        Accept(buffer[..read]);
        return read;
    }

    public void Verify()
    {
        if (_length < 20) throw new InvalidDataException("Git pack 太短，缺少校验和");
        var expected = _tail;
        var actual = _hash.GetHashAndReset();
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new InvalidDataException(
                $"Git pack SHA-1 校验失败：{Convert.ToHexString(expected).ToLowerInvariant()} != {Convert.ToHexString(actual).ToLowerInvariant()}");
        }
    }

    private void Accept(ReadOnlySpan<byte> bytes)
    {
        Received += bytes.Length;
        _progress?.Invoke(Received);
        // 仅保留最后 20 字节；按块校验，避免每个字节分配一个数组。
        var consumed = Math.Max(0, _length + bytes.Length - _tail.Length);
        var fromTail = Math.Min(consumed, _length);
        if (fromTail > 0)
        {
            _hash.AppendData(_tail.AsSpan(0, fromTail));
            _tail.AsSpan(fromTail, _length - fromTail).CopyTo(_tail);
            _length -= fromTail;
        }
        var fromInput = consumed - fromTail;
        if (fromInput > 0) _hash.AppendData(bytes[..fromInput]);
        bytes[fromInput..].CopyTo(_tail.AsSpan(_length));
        _length += bytes.Length - fromInput;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hash.Dispose();
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
