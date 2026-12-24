// A mesh scripts can't read, read back from the graphics card. Needs Unity 2021.2, so game 1.1 or later: every method
// here is NoInlining, and is called only once a tree was found, so older builds never compile one.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
#if NET6_0_OR_GREATER
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif

namespace ModdingToolkit
{
    internal sealed class SceneryMesh
    {
        private VertexAttributeDescriptor[] attributes;
        private int[] strides;
        private byte[][] streams;
        private Vector3[] positions;
#if NET6_0_OR_GREATER
        private static bool fastDiffers;
#endif

        internal int[] Indices { get; private set; }

        /// <summary>The vertices of a mesh. <see cref="ReadIndices"/> is the second half.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static SceneryMesh ReadVertices(Mesh mesh)
        {
            var t = new SceneryMesh { attributes = mesh.GetVertexAttributes() };
            int n = mesh.vertexCount, count = t.attributes.Max(a => a.stream) + 1;
            t.strides = new int[count];
            t.streams = new byte[count][];
            for (int s = 0; s < count; s++)
            {
                t.strides[s] = mesh.GetVertexBufferStride(s);
                t.streams[s] = Get(mesh.GetVertexBuffer(s), n * t.strides[s]);
                if (t.streams[s].All(v => v == 0)) throw new InvalidOperationException($"vertex stream {s} came back empty");
            }
            var position = t.attributes.First(a => a.attribute == VertexAttribute.Position);
            int offset = mesh.GetVertexAttributeOffset(VertexAttribute.Position), stride = t.strides[position.stream];
            var from = t.streams[position.stream];
            bool half = position.format == VertexAttributeFormat.Float16;
            if (!half && position.format != VertexAttributeFormat.Float32) throw new NotSupportedException("positions are " + position.format);
            float At(int at) => half ? Mathf.HalfToFloat(BitConverter.ToUInt16(from, at)) : BitConverter.ToSingle(from, at);
            t.positions = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                int at = i * stride + offset, step = half ? 2 : 4;
                t.positions[i] = new Vector3(At(at), At(at + step), At(at + 2 * step));
            }
            return t;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void ReadIndices(Mesh mesh)
        {
            bool wide = mesh.indexFormat == IndexFormat.UInt32;
            int start = (int)mesh.GetIndexStart(0), length = (int)mesh.GetIndexCount(0), vertex = (int)mesh.GetBaseVertex(0), size = wide ? 4 : 2;
            byte[] raw = Get(mesh.GetIndexBuffer(), -1);
            var read = new int[length];
            for (int i = 0; i < length; i++)
                read[i] = vertex + (wide ? BitConverter.ToInt32(raw, (start + i) * size) : BitConverter.ToUInt16(raw, (start + i) * size));
            if (read.All(v => v == vertex)) throw new InvalidOperationException("the index buffer came back empty");
            Indices = read;
        }

        /// <summary>x, y, z of every vertex, through <paramref name="space"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal float[] World(Matrix4x4 space)
        {
            var at = new float[positions.Length * 3];
            for (int i = 0; i < positions.Length; i++)
            {
                var p = space.MultiplyPoint3x4(positions[i]);
                at[i * 3] = p.x;
                at[i * 3 + 1] = p.y;
                at[i * 3 + 2] = p.z;
            }
            return at;
        }

        internal int VertexCount => positions.Length;

        /// <summary>A new mesh with only these triangles and the vertices they use.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal Mesh Build(string name, Func<int, bool> keep)
        {
            var made = MeshCut.Keep(Indices, positions.Length, keep, out var order);
            if (made.Length == 0) return null;
            var mesh = new Mesh { name = name, indexFormat = order.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            try
            {
                mesh.SetVertexBufferParams(order.Length, attributes);
                for (int s = 0; s < streams.Length; s++)
                {
                    var data = new byte[order.Length * strides[s]];
                    for (int i = 0; i < order.Length; i++) Buffer.BlockCopy(streams[s], order[i] * strides[s], data, i * strides[s], strides[s]);
#if NET6_0_OR_GREATER
                    // Not the generic SetVertexBufferData: IL2CPP may have no code for it with bytes.
                    mesh.InternalSetVertexBufferDataFromArray(s, new Il2CppStructArray<byte>(data).Cast<Il2CppSystem.Array>(), 0, 0, data.Length, 1, MeshUpdateFlags.Default);
#else
                    mesh.SetVertexBufferData(data, 0, 0, data.Length, s);
#endif
                }
                mesh.SetIndices(made, MeshTopology.Triangles, 0, true, 0);
                mesh.RecalculateBounds();   // SetIndices only sets the submesh's; with an empty box the mesh is never drawn
                mesh.UploadMeshData(true);
                mesh.hideFlags = HideFlags.HideAndDontSave;   // only our own Destroy frees it
            }
            catch
            {
                UnityEngine.Object.Destroy(mesh);
                throw;
            }
            return mesh;
        }

        /// <summary>The buffer's first bytes (-1: all of them). Lets go of the buffer: it's only a handle to the mesh's own.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte[] Get(GraphicsBuffer buffer, int bytes)
        {
            if (buffer == null) throw new InvalidOperationException("no buffer");
            try
            {
                if (bytes < 0) bytes = buffer.count * buffer.stride;
#if NET6_0_OR_GREATER
                // A .NET array would be filled in a copy that's thrown away.
                var data = new Il2CppStructArray<byte>(bytes);
                buffer.GetData(data.Cast<Il2CppSystem.Array>());
                if (!fastDiffers)
                {
                    // Element by element is slow: copy the array's memory, and check both ends against the slow way.
                    var fast = new byte[bytes];
                    Marshal.Copy(data.Pointer + 4 * IntPtr.Size, fast, 0, bytes);
                    bool same = true;
                    for (int i = 0; i < bytes && same; i++)
                        if (i < 64 || i >= bytes - 64) same = fast[i] == data[i];
                    if (same) return fast;
                    fastDiffers = true;
                    ModdingToolkitPlugin.LogSource?.LogWarning("[world objects] [tree] the fast array copy differs; using the slow one");
                }
                return data;
#else
                var data = new byte[bytes];
                buffer.GetData(data);
                return data;
#endif
            }
            finally { buffer.Release(); }
        }
    }
}
