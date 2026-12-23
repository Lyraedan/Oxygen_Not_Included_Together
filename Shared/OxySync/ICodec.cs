using System;

namespace Shared.OxySync
{
    public interface ICodec<T>
    {
        byte[] Encode(T value);
        bool TryDecode(byte[] data, out T value);
    }
}
