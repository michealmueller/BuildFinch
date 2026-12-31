using System.Buffers.Binary;
using System.Text;

namespace BuildFinch;

internal sealed partial class MobilePackage
{
    // Android ResXMLTree chunks and ResStringPool (ResourceTypes.h).
    static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
    static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    static string PoolString(ReadOnlySpan<byte> pool, uint index)
    {
        if (index == uint.MaxValue) return "";
        if (index >= U32(pool, 8)) throw new InvalidDataException();
        int i = checked((int)(U32(pool, 20) + U32(pool, U16(pool, 2) + (int)index * 4)));
        if ((U32(pool, 16) & 0x100) != 0)
        {
            // UTF-8 entries prefix both the UTF-16 character count and byte count.
            if ((pool[i++] & 128) != 0) i++;
            int length = pool[i++];
            if (length >= 128) length = ((length & 127) << 8) | pool[i++];
            return length > 4096 ? "" : Encoding.UTF8.GetString(pool.Slice(i, length));
        }
        int chars = U16(pool, i);
        return chars > 1024 ? "" : Encoding.Unicode.GetString(pool.Slice(i + 2, chars * 2));
    }

    void ReadBinaryXml(byte[] bytes, CancellationToken ct)
    {
        if (U16(bytes, 0) != 3 || U32(bytes, 4) != bytes.Length) throw new InvalidDataException();
        ReadOnlySpan<byte> pool = default;
        int depth = 0;
        for (int pos = U16(bytes, 2); pos < bytes.Length;)
        {
            ct.ThrowIfCancellationRequested();
            int size = checked((int)U32(bytes, pos + 4));
            if (size < 8) throw new InvalidDataException();
            var chunk = bytes.AsSpan(pos, size);
            pos += size;
            switch (U16(chunk, 0))
            {
                case 1: pool = chunk; break;
                case 0x103:
                    if (--depth < 0) throw new InvalidDataException();
                    break;
                case 0x102:
                    if (++depth > 2) break;
                    var node = chunk[U16(chunk, 2)..];
                    string element = PoolString(pool, U32(node, 4));
                    if (depth == 1 && element != "manifest") throw new InvalidDataException();
                    int start = U16(node, 8), stride = U16(node, 10), count = U16(node, 12);
                    if (stride < 20 || count > 1024) throw new InvalidDataException();
                    var attributes = new Dictionary<string, string>();
                    for (int j = 0; j < count; j++)
                    {
                        var attr = node.Slice(start + j * stride, stride);
                        var name = PoolString(pool, U32(attr, 4));
                        uint raw = U32(attr, 8), value = U32(attr, 16);
                        attributes[name] = raw != uint.MaxValue ? PoolString(pool, raw) : attr[15] switch
                        {
                            3 => PoolString(pool, value),
                            16 or 17 => value.ToString(),
                            1 => $"Resource 0x{value:X8}",
                            _ => ""
                        };
                    }
                    AndroidElement(element, attributes);
                    break;
            }
        }
        if (depth != 0) throw new InvalidDataException();
    }

    // AAB manifests use AAPT2 Resources.proto. Walk only the root and its direct children.
    readonly record struct ProtoField(int Id, ReadOnlyMemory<byte> Data, ulong Number)
    {
        public string Text => Data.Length <= 4096 ? Encoding.UTF8.GetString(Data.Span) : "";
    }

    static IEnumerable<ProtoField> Proto(ReadOnlyMemory<byte> bytes)
    {
        int pos = 0;
        ulong Varint()
        {
            ulong result = 0;
            for (int shift = 0; shift < 64 && pos < bytes.Length; shift += 7)
            {
                byte part = bytes.Span[pos++];
                if (shift == 63 && part > 1) throw new InvalidDataException();
                result |= (ulong)(part & 127) << shift;
                if (part < 128) return result;
            }
            throw new InvalidDataException();
        }
        while (pos < bytes.Length)
        {
            var tag = checked((uint)Varint());
            int id = (int)(tag >> 3);
            if (id == 0) throw new InvalidDataException();
            switch (tag & 7)
            {
                case 0: yield return new(id, default, Varint()); break;
                case 2:
                    int length = checked((int)Varint());
                    yield return new(id, bytes.Slice(pos, length), 0);
                    pos += length;
                    break;
                case 1: pos += 8; break;
                case 5: pos += 4; break;
                default: throw new InvalidDataException();
            }
        }
        if (pos != bytes.Length) throw new InvalidDataException();
    }

    static string CompiledValue(ReadOnlyMemory<byte> item)
    {
        foreach (var field in Proto(item))
        {
            if (field.Id is 2 or 3) return Proto(field.Data).FirstOrDefault(f => f.Id == 1).Text;
            if (field.Id == 7)
                foreach (var value in Proto(field.Data))
                    if (value.Id is 6 or 7) return value.Number.ToString();
            if (field.Id == 1)
                foreach (var value in Proto(field.Data))
                    if (value.Id == 2) return $"Resource 0x{value.Number:X8}";
        }
        return "";
    }

    void ReadProtoNode(ReadOnlyMemory<byte> node, int depth)
    {
        var element = Proto(node).FirstOrDefault(f => f.Id == 1).Data;
        string name = "";
        var attributes = new Dictionary<string, string>();
        foreach (var field in Proto(element))
        {
            if (field.Id == 3) name = field.Text;
            if (field.Id == 5 && depth == 0) ReadProtoNode(field.Data, 1);
            if (field.Id != 4) continue;
            string key = "", value = "", compiled = "";
            foreach (var part in Proto(field.Data))
            {
                if (part.Id == 2) key = part.Text;
                if (part.Id == 3) value = part.Text;
                if (part.Id == 6) compiled = CompiledValue(part.Data);
            }
            if (attributes.Count > 1024) throw new InvalidDataException();
            attributes[key] = value.Length > 0 ? value : compiled;
        }
        if (depth == 0 && name != "manifest") throw new InvalidDataException();
        AndroidElement(name, attributes);
    }
}
