using System.Buffers.Binary;
using System.Text;

namespace PhoenixLmdb.Sql.Execution;

/// <summary>
/// Byte formats for the catalog, rows and keys.
/// </summary>
/// <remarks>
/// Rows are tagged cells, so a row decodes without reference to its schema. Keys are order-preserving:
/// comparing encoded keys bytewise gives the same order as comparing the values.
/// </remarks>
internal static class StorageCodec
{
    private const byte NullTag = 0;
    private const byte BooleanTag = 1;
    private const byte IntegerTag = 2;
    private const byte RealTag = 3;
    private const byte TextTag = 4;
    private const ulong SignBit = 0x8000_0000_0000_0000UL;

    public static byte[] EncodeRow(object?[] row)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var cell in row)
            {
                switch (cell)
                {
                    case null:
                        writer.Write(NullTag);
                        break;
                    case bool boolean:
                        writer.Write(BooleanTag);
                        writer.Write(boolean);
                        break;
                    case long integer:
                        writer.Write(IntegerTag);
                        writer.Write(integer);
                        break;
                    case double real:
                        writer.Write(RealTag);
                        writer.Write(real);
                        break;
                    case string text:
                        writer.Write(TextTag);
                        writer.Write(text);
                        break;
                    default:
                        throw new InvalidOperationException($"Cannot store a {cell.GetType().Name} value.");
                }
            }
        }

        return stream.ToArray();
    }

    public static object?[] DecodeRow(byte[] bytes, int columnCount)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        var row = new object?[columnCount];
        for (var i = 0; i < columnCount; i++)
        {
            row[i] = reader.ReadByte() switch
            {
                NullTag => (object?)null,
                BooleanTag => reader.ReadBoolean(),
                IntegerTag => reader.ReadInt64(),
                RealTag => reader.ReadDouble(),
                TextTag => reader.ReadString(),
                _ => throw new InvalidDataException("Corrupt row in SQL table."),
            };
        }

        return row;
    }

    public static byte[] EncodeTable(TableSchema table)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(table.Name);
            writer.Write(table.Columns.Count);
            foreach (var column in table.Columns)
            {
                writer.Write(column.Name);
                writer.Write((byte)column.Type);
                writer.Write(column.PrimaryKey);
            }
        }

        return stream.ToArray();
    }

    public static TableSchema DecodeTable(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        var name = reader.ReadString();
        var count = reader.ReadInt32();
        var columns = new List<ColumnSchema>(count);
        for (var i = 0; i < count; i++)
        {
            var columnName = reader.ReadString();
            var type = (ColumnType)reader.ReadByte();
            var primaryKey = reader.ReadBoolean();
            columns.Add(new ColumnSchema(columnName, type, primaryKey));
        }

        return new TableSchema(name, columns);
    }

    /// <summary>Row id key for tables without a primary key: big-endian, so ids sort in insertion order.</summary>
    public static byte[] EncodeRowId(long id)
    {
        var key = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(key, id);
        return key;
    }

    public static long DecodeRowId(ReadOnlySpan<byte> key) => BinaryPrimitives.ReadInt64BigEndian(key);

    /// <summary>Key for a non-null primary-key value. The value must already be coerced to <paramref name="type"/>.</summary>
    public static byte[] EncodePrimaryKey(object value, ColumnType type)
    {
        switch (type)
        {
            case ColumnType.BigInt:
            {
                // Flipping the sign bit makes negative numbers sort before positive ones.
                var key = new byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(key, (ulong)(long)value ^ SignBit);
                return key;
            }

            case ColumnType.Real:
            {
                var real = (double)value;
                if (double.IsNaN(real))
                {
                    throw new SqlExecutionException("PRIMARY KEY cannot be NaN");
                }

                if (real == 0)
                {
                    real = 0.0; // -0.0 and 0.0 compare equal, so they must share one key.
                }

                var bits = BitConverter.DoubleToInt64Bits(real);
                var ordered = bits < 0 ? ~(ulong)bits : (ulong)bits ^ SignBit;
                var key = new byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(key, ordered);
                return key;
            }

            case ColumnType.Boolean:
                return [(byte)((bool)value ? 1 : 0)];

            case ColumnType.Text:
            {
                var bytes = Encoding.UTF8.GetBytes((string)value);
                if (bytes.Length == 0)
                {
                    throw new SqlExecutionException("PRIMARY KEY text must not be empty");
                }

                return bytes;
            }

            default:
                throw new SqlExecutionException($"Unsupported PRIMARY KEY type: {type}");
        }
    }
}
