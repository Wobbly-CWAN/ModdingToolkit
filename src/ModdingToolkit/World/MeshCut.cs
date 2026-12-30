using System;
using System.Collections.Generic;

namespace ModdingToolkit
{
    /// <summary>Cutting one thing out of a mesh, on plain arrays: no Unity types, so it's tested without the game.</summary>
    internal static class MeshCut
    {
        /// <summary>
        /// Runs of consecutive triangles wholly inside an upright cylinder whose length is exactly one of
        /// <paramref name="sizes"/>, each as the numbers of its triangles. <paramref name="world"/> holds x, y, z per vertex. The
        /// cylinder reaches from <paramref name="below"/> under y to <paramref name="height"/> over it.
        /// </summary>
        internal static List<int[]> ExactRuns(float[] world, int[] indices, float x, float y, float z, float radius, float below, float height, int[] sizes)
        {
            var inside = new bool[world.Length / 3];
            for (int i = 0; i < inside.Length; i++)
            {
                float dx = world[i * 3] - x, dy = world[i * 3 + 1] - y, dz = world[i * 3 + 2] - z;
                inside[i] = dx * dx + dz * dz <= radius * radius && dy > -below && dy < height;
            }
            var found = new List<int[]>();
            int triangles = indices.Length / 3, run = 0;
            for (int i = 0; i <= triangles; i++)
            {
                if (i < triangles && inside[indices[i * 3]] && inside[indices[i * 3 + 1]] && inside[indices[i * 3 + 2]]) { run++; continue; }
                if (run > 0 && Array.IndexOf(sizes, run) >= 0)
                {
                    var one = new int[run];
                    for (int t = 0; t < run; t++) one[t] = i - run + t;
                    found.Add(one);
                }
                run = 0;
            }
            return found;
        }

        /// <summary>
        /// The indices of the kept triangles, for a mesh with only the vertices they use. <paramref name="order"/>: the old
        /// vertex of each new one.
        /// </summary>
        internal static int[] Keep(int[] indices, int vertexCount, Func<int, bool> keepTriangle, out int[] order)
        {
            var place = new int[vertexCount];   // the new vertex + 1; 0: not used yet
            var used = new List<int>();
            var made = new List<int>(indices.Length);
            for (int t = 0; t < indices.Length / 3; t++)
            {
                if (!keepTriangle(t)) continue;
                for (int i = t * 3; i < t * 3 + 3; i++)
                {
                    int old = indices[i];
                    if (place[old] == 0) { used.Add(old); place[old] = used.Count; }
                    made.Add(place[old] - 1);
                }
            }
            order = used.ToArray();
            return made.ToArray();
        }
    }
}
