using System;
using System.IO;
using Android.Content.Res;
using Java.IO;
using Java.Nio;
using Java.Nio.Channels;

namespace GalaxyEggbert.Droid;

/// <summary>An asset that is stored in the package uncompressed, as a stream that can go to any place: a zip is read from its end.</summary>
public sealed class AssetSlice : Stream
{
    private readonly FileInputStream input_;
    private readonly FileChannel channel_;
    private readonly long start_;

    public AssetSlice(AssetFileDescriptor asset)
    {
        input_ = new FileInputStream(asset.FileDescriptor);
        channel_ = input_.Channel!;
        (start_, Length) = (asset.StartOffset, asset.Length);
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; }
    public override long Position { get; set; }

    public override int Read(byte[] buffer, int offset, int count)
    {
        count = (int)Math.Min(count, Length - Position);
        if (count <= 0) return 0;
        using var into = ByteBuffer.Allocate(count)!;
        int read = channel_.Read(into, start_ + Position);
        if (read <= 0) return 0;
        into.Flip();
        into.Get(buffer, offset, read);
        Position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => Position + offset,
        _ => Length + offset,
    };

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) input_.Dispose();
        base.Dispose(disposing);
    }
}
