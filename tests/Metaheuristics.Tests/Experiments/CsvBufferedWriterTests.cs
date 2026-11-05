using Anastasya.Metaheuristics.Experiments.Output;

namespace Anastasya.Metaheuristics.Tests.Experiments;

/// <summary>验证固定容量字节写入器的批次边界和实际 Stream 故障。</summary>
public sealed class CsvBufferedWriterTests
{
    /// <summary>只有容量触发或明确收尾才写出，尾批不会在正常收尾时丢失。</summary>
    [Xunit.Fact]
    public void CapacityTriggersBatchWritesAndCompletionDrainsTheRemainder()
    {
        using var stream = new RecordingStream();
        using var writer = new CsvBufferedWriter(stream, 8);
        writer.Write([1, 2, 3]);
        writer.Write([4, 5, 6]);
        Xunit.Assert.Empty(stream.Writes);
        writer.Write([7, 8, 9]);
        Xunit.Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, Xunit.Assert.Single(stream.Writes));
        Xunit.Assert.Equal(1, stream.FlushCalls);
        writer.Flush();
        Xunit.Assert.Equal(new byte[] { 7, 8, 9 }, stream.Writes[1]);
        Xunit.Assert.Equal(2, stream.FlushCalls);
        writer.Flush();
        Xunit.Assert.Equal(2, stream.FlushCalls);
    }

    /// <summary>超大记录先排空已有完整记录，直接写出后仍使用原容量。</summary>
    [Xunit.Fact]
    public void OversizedRecordBypassesTheBufferWithoutGrowingIt()
    {
        using var stream = new RecordingStream();
        using var writer = new CsvBufferedWriter(stream, 4);
        writer.Write([1, 2]);
        writer.Write([3, 4, 5, 6, 7, 8]);
        writer.Write([9, 10]);
        Xunit.Assert.Equal(2, stream.Writes.Count);
        Xunit.Assert.Equal(new byte[] { 1, 2 }, stream.Writes[0]);
        Xunit.Assert.Equal(new byte[] { 3, 4, 5, 6, 7, 8 }, stream.Writes[1]);
        writer.Write([11, 12]);
        Xunit.Assert.Equal(new byte[] { 9, 10, 11, 12 }, stream.Writes[2]);
        Xunit.Assert.Equal(3, stream.FlushCalls);
    }

    /// <summary>正好填满时写出一次；容量一提供每条记录排空的测量基线。</summary>
    [Xunit.Theory]
    [Xunit.InlineData(1)]
    [Xunit.InlineData(4)]
    public void ExactCapacityWritesAndFlushesOnce(int capacity)
    {
        using var stream = new RecordingStream();
        using var writer = new CsvBufferedWriter(stream, capacity);
        writer.Write(new byte[capacity]);
        Xunit.Assert.Single(stream.Writes);
        Xunit.Assert.Equal(1, stream.FlushCalls);
    }

    /// <summary>写入或刷新故障保持原异常，清理不再次尝试写出未保存的记录。</summary>
    [Xunit.Theory]
    [Xunit.InlineData(true)]
    [Xunit.InlineData(false)]
    public void WriteAndFlushFailuresPropagateAndCleanupDoesNotRetry(bool failWrite)
    {
        var failure = new IOException(failWrite ? "write" : "flush");
        var stream = new RecordingStream { WriteFailure = failWrite ? failure : null, FlushFailure = failWrite ? null : failure };
        var writer = new CsvBufferedWriter(stream, 8);
        writer.Write([1, 2, 3]);
        Xunit.Assert.Same(failure, Xunit.Assert.Throws<IOException>(writer.Flush));
        writer.Dispose();
        Xunit.Assert.Equal(1, stream.WriteCalls);
        Xunit.Assert.Equal(1, stream.DisposeCalls);
    }

    /// <summary>释放故障可观察，正常完成所需的刷新由调用方显式负责。</summary>
    [Xunit.Fact]
    public void DisposeFailurePropagatesWithoutImplicitDrain()
    {
        var failure = new IOException("dispose");
        var stream = new RecordingStream { DisposeFailure = failure };
        var writer = new CsvBufferedWriter(stream, 8);
        writer.Write([1, 2, 3]);
        Xunit.Assert.Same(failure, Xunit.Assert.Throws<IOException>(writer.Dispose));
        Xunit.Assert.Empty(stream.Writes);
        Xunit.Assert.Equal(0, stream.FlushCalls);
    }

    /// <summary>真实文件保存流程同时遭遇写入或刷新、关闭故障时保留主要异常并尝试关闭。</summary>
    [Xunit.Theory]
    [Xunit.InlineData(true)]
    [Xunit.InlineData(false)]
    public void FileWriteOrFlushFailureTakesPrecedenceOverDisposeFailure(bool failWrite)
    {
        var primary = new IOException(failWrite ? "primary write" : "primary flush");
        var stream = new RecordingStream
        {
            WriteFailure = failWrite ? primary : null,
            FlushFailure = failWrite ? null : primary,
            DisposeFailure = new IOException("secondary close"),
        };

        var observed = Xunit.Assert.Throws<IOException>(() => CsvCaseOutput.WriteFile(stream, static target => target.Write([1, 2, 3])));

        Xunit.Assert.Same(primary, observed);
        Xunit.Assert.Equal(1, stream.WriteCalls);
        Xunit.Assert.Equal(failWrite ? 0 : 1, stream.FlushCalls);
        Xunit.Assert.Equal(1, stream.DisposeCalls);
    }

    /// <summary>没有先前错误时，真实文件流程的关闭错误直接报告给调用方。</summary>
    [Xunit.Fact]
    public void FileDisposeFailurePropagatesWhenWriteAndFlushSucceeded()
    {
        var failure = new IOException("close");
        var stream = new RecordingStream { DisposeFailure = failure };

        var observed = Xunit.Assert.Throws<IOException>(() => CsvCaseOutput.WriteFile(stream, static target => target.Write([1, 2, 3])));

        Xunit.Assert.Same(failure, observed);
        Xunit.Assert.Equal(1, stream.WriteCalls);
        Xunit.Assert.Equal(1, stream.FlushCalls);
        Xunit.Assert.Equal(1, stream.DisposeCalls);
    }

    private sealed class RecordingStream : Stream
    {
        internal List<byte[]> Writes { get; } = [];

        internal int WriteCalls { get; private set; }

        internal int FlushCalls { get; private set; }

        internal int DisposeCalls { get; private set; }

        internal Exception? WriteFailure { get; init; }

        internal Exception? FlushFailure { get; init; }

        internal Exception? DisposeFailure { get; init; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
            FlushCalls++;
            if (FlushFailure is { } failure)
            {
                throw failure;
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            WriteCalls++;
            if (WriteFailure is { } failure)
            {
                throw failure;
            }

            Writes.Add(buffer.ToArray());
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCalls++;
                if (DisposeFailure is { } failure)
                {
                    throw failure;
                }
            }

            base.Dispose(disposing);
        }
    }
}
