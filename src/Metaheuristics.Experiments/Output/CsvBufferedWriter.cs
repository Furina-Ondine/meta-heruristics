namespace Anastasya.Metaheuristics.Experiments.Output;

// The buffer owns bytes, never run objects. Oversized records bypass its fixed capacity.
internal sealed class CsvBufferedWriter : IDisposable
{
    private readonly Stream _stream;
    private readonly byte[] _buffer;
    private int _count;

    internal CsvBufferedWriter(Stream stream, int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _stream = stream;
        _buffer = new byte[capacity];
    }

    internal void Write(ReadOnlySpan<byte> record)
    {
        if (record.Length > _buffer.Length - _count)
        {
            Flush();
        }

        if (record.Length >= _buffer.Length)
        {
            _stream.Write(record);
            _stream.Flush();
            return;
        }

        record.CopyTo(_buffer.AsSpan(_count));
        _count += record.Length;
        if (_count == _buffer.Length)
        {
            Flush();
        }
    }

    internal void Flush()
    {
        if (_count > 0)
        {
            _stream.Write(_buffer.AsSpan(0, _count));
            _count = 0;
            _stream.Flush();
        }
    }

    // Completion explicitly flushes. Cleanup after a failed operation only releases resources.
    public void Dispose() => _stream.Dispose();
}
