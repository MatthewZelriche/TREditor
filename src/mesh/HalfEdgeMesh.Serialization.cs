using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using Godot;
using TREditor.Mesh.Storage;

namespace TREditor.Mesh;

// Binary layout, all values little-endian:
//   header:    8-byte magic, u32 version, u32 vertex count, u32 half-edge count, u32 face count
//   vertex:    u32 outgoing, 3 f32 position
//   half-edge: u32 origin, u32 twin, u32 previous, u32 next, u32 face, 2 f32 UV
//   face:      u32 boundary, u32 material ID (0 for the default surface)
//   trailer:   u32 CRC-32 of every preceding byte
// Handles are written as dense row indices, with NullHandle for an absent handle.
internal sealed unsafe partial class HalfEdgeMesh
{
    private const uint FormatVersion = 2;
    private const int HeaderSize = 24;
    private const int VertexRecordSize = 16;
    private const int HalfEdgeRecordSize = 28;
    private const int FaceRecordSize = 8;
    private const int ChecksumSize = 4;
    private const uint NullHandle = uint.MaxValue;

    private static ReadOnlySpan<byte> Magic => "TRHEMESH"u8;

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public byte[] Serialize()
    {
        if (_isRecording)
        {
            throw new InvalidOperationException("A mesh cannot be serialized while recording.");
        }
        string? topologyError = FindTopologyError();
        if (topologyError is not null)
        {
            throw new InvalidOperationException(
                $"A mesh with invalid topology cannot be serialized: {topologyError}."
            );
        }

        int[] vertexIndices = DenseIndices(_vertices);
        int[] halfEdgeIndices = DenseIndices(_halfEdges);
        int[] faceIndices = DenseIndices(_faces);

        long size = SerializedSize(
            (uint)_vertices.Count,
            (uint)_halfEdges.Count,
            (uint)_faces.Count
        );
        if (size > Array.MaxLength)
        {
            throw new InvalidOperationException("The mesh is too large to serialize.");
        }

        byte[] data = new byte[size];
        SpanWriter writer = new(data);
        writer.WriteBytes(Magic);
        writer.WriteUInt32(FormatVersion);
        writer.WriteUInt32((uint)_vertices.Count);
        writer.WriteUInt32((uint)_halfEdges.Count);
        writer.WriteUInt32((uint)_faces.Count);

        foreach (Vertex vertex in _vertices.AsReadOnlySpan())
        {
            if (!vertex.Position.IsFinite())
            {
                throw new InvalidOperationException(
                    "A mesh with non-finite positions cannot be serialized."
                );
            }
            writer.WriteHandle(vertex.Outgoing, halfEdgeIndices);
            writer.WriteVector3(vertex.Position);
        }

        foreach (HalfEdge edge in _halfEdges.AsReadOnlySpan())
        {
            if (!edge.UV.IsFinite())
            {
                throw new InvalidOperationException(
                    "A mesh with non-finite UVs cannot be serialized."
                );
            }
            writer.WriteHandle(edge.Origin, vertexIndices);
            writer.WriteHandle(edge.Twin, halfEdgeIndices);
            writer.WriteHandle(edge.Previous, halfEdgeIndices);
            writer.WriteHandle(edge.Next, halfEdgeIndices);
            writer.WriteHandle(edge.Face, faceIndices);
            writer.WriteVector2(edge.UV);
        }

        foreach (Face face in _faces.AsReadOnlySpan())
        {
            writer.WriteHandle(face.Boundary, halfEdgeIndices);
            writer.WriteUInt32(face.MaterialId);
        }

        writer.WriteUInt32(Crc32(data.AsSpan(0, data.Length - ChecksumSize)));
        Debug.Assert(writer.Offset == data.Length);
        return data;
    }

    // Throws InvalidDataException for malformed, unsupported, or corrupt data.
    public static HalfEdgeMesh Deserialize(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize + ChecksumSize)
        {
            throw InvalidData("truncated header");
        }

        SpanReader reader = new(data[..^ChecksumSize]);
        if (!reader.ReadBytes(Magic.Length).SequenceEqual(Magic))
        {
            throw InvalidData("bad magic");
        }
        uint version = reader.ReadUInt32();
        if (version != FormatVersion)
        {
            throw InvalidData($"unsupported format version {version}");
        }

        uint vertexCount = reader.ReadUInt32();
        uint halfEdgeCount = reader.ReadUInt32();
        uint faceCount = reader.ReadUInt32();
        if (SerializedSize(vertexCount, halfEdgeCount, faceCount) != data.Length)
        {
            throw InvalidData("size does not match record counts");
        }

        uint storedChecksum = BinaryPrimitives.ReadUInt32LittleEndian(data[^ChecksumSize..]);
        if (Crc32(data[..^ChecksumSize]) != storedChecksum)
        {
            throw InvalidData("checksum mismatch");
        }

        // The size check bounds every count by the input length, so all fit in an int.
        HalfEdgeMesh mesh = new();
        try
        {
            mesh._vertices.Reserve((int)vertexCount);
            mesh._halfEdges.Reserve((int)halfEdgeCount);
            mesh._faces.Reserve((int)faceCount);

            for (uint index = 0; index < vertexCount; index++)
            {
                Vertex vertex = new()
                {
                    Outgoing = reader.ReadHandle<HalfEdgeMapTag>(halfEdgeCount, nullable: true),
                    Position = reader.ReadVector3(),
                };
                VertexID handle = mesh._vertices.Add(vertex);
                Debug.Assert(handle.Value == index);
            }

            for (uint index = 0; index < halfEdgeCount; index++)
            {
                HalfEdge edge = new()
                {
                    Origin = reader.ReadHandle<VertexMapTag>(vertexCount, nullable: false),
                    Twin = reader.ReadHandle<HalfEdgeMapTag>(halfEdgeCount, nullable: false),
                    Previous = reader.ReadHandle<HalfEdgeMapTag>(halfEdgeCount, nullable: false),
                    Next = reader.ReadHandle<HalfEdgeMapTag>(halfEdgeCount, nullable: false),
                    Face = reader.ReadHandle<FaceMapTag>(faceCount, nullable: true),
                    UV = reader.ReadVector2(),
                };
                HalfEdgeID handle = mesh._halfEdges.Add(edge);
                Debug.Assert(handle.Value == index);
            }

            for (uint index = 0; index < faceCount; index++)
            {
                Face face = new()
                {
                    Boundary = reader.ReadHandle<HalfEdgeMapTag>(halfEdgeCount, nullable: false),
                    MaterialId = reader.ReadUInt32(),
                };
                FaceID handle = mesh._faces.Add(face);
                Debug.Assert(handle.Value == index);
            }
            Debug.Assert(reader.Offset == data.Length - ChecksumSize);

            string? topologyError = mesh.FindTopologyError();
            if (topologyError is not null)
            {
                throw InvalidData(topologyError);
            }
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
    }

    private static long SerializedSize(uint vertexCount, uint halfEdgeCount, uint faceCount)
    {
        return HeaderSize
            + ((long)vertexCount * VertexRecordSize)
            + ((long)halfEdgeCount * HalfEdgeRecordSize)
            + ((long)faceCount * FaceRecordSize)
            + ChecksumSize;
    }

    // Maps each live slot index to the row's dense index, which is the handle written to disk.
    private static int[] DenseIndices<TTag, T>(SlotMap<TTag, T> map)
        where T : unmanaged
    {
        int[] indices = new int[map.SlotCount];
        for (int denseIndex = 0; denseIndex < map.Count; denseIndex++)
        {
            indices[map.HandleAt(denseIndex).SlotIndex] = denseIndex;
        }
        return indices;
    }

    private static InvalidDataException InvalidData(string reason)
    {
        return new InvalidDataException($"Invalid HalfEdgeMesh binary data: {reason}.");
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xffffffffu;
        foreach (byte value in data)
        {
            crc = Crc32Table[(crc ^ value) & 0xff] ^ (crc >> 8);
        }
        return ~crc;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
            }
            table[index] = crc;
        }
        return table;
    }

    private ref struct SpanWriter(Span<byte> data)
    {
        private readonly Span<byte> _data = data;
        private int _offset;

        public readonly int Offset => _offset;

        public void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(_data[_offset..]);
            _offset += bytes.Length;
        }

        public void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_data[_offset..], value);
            _offset += sizeof(uint);
        }

        public void WriteSingle(float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(_data[_offset..], value);
            _offset += sizeof(float);
        }

        public void WriteHandle<TTag>(SlotHandle<TTag> handle, int[] denseIndices)
        {
            WriteUInt32(handle.IsValid ? (uint)denseIndices[handle.SlotIndex] : NullHandle);
        }

        public void WriteVector2(Vector2 value)
        {
            WriteSingle((float)value.X);
            WriteSingle((float)value.Y);
        }

        public void WriteVector3(Vector3 value)
        {
            WriteSingle((float)value.X);
            WriteSingle((float)value.Y);
            WriteSingle((float)value.Z);
        }
    }

    // Callers validate the total length up front, so reads never run past the end.
    private ref struct SpanReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _offset;

        public readonly int Offset => _offset;

        public ReadOnlySpan<byte> ReadBytes(int count)
        {
            ReadOnlySpan<byte> bytes = _data.Slice(_offset, count);
            _offset += count;
            return bytes;
        }

        public uint ReadUInt32()
        {
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(_data[_offset..]);
            _offset += sizeof(uint);
            return value;
        }

        public float ReadSingle()
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(_data[_offset..]);
            _offset += sizeof(float);
            return value;
        }

        public SlotHandle<TTag> ReadHandle<TTag>(uint count, bool nullable)
        {
            uint value = ReadUInt32();
            if (value == NullHandle && nullable)
            {
                return SlotHandle<TTag>.Invalid;
            }
            if (value >= count)
            {
                throw InvalidData("record contains a dangling handle");
            }
            return new SlotHandle<TTag>(value);
        }

        public Vector2 ReadVector2()
        {
            Vector2 value = new(ReadSingle(), ReadSingle());
            if (!value.IsFinite())
            {
                throw InvalidData("record contains a non-finite UV");
            }
            return value;
        }

        public Vector3 ReadVector3()
        {
            Vector3 value = new(ReadSingle(), ReadSingle(), ReadSingle());
            if (!value.IsFinite())
            {
                throw InvalidData("record contains a non-finite position");
            }
            return value;
        }
    }
}
