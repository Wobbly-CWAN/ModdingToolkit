// Steam: the camera fix installs only when UpdateCamera still has the standing test it was written against.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace ModdingToolkit
{
    internal static class CameraFixBody
    {
        internal static bool Check(MethodBase m, out string why)
        {
            var il = PatchProcessor.GetOriginalInstructions(m);   // the original, whatever other mods' transpilers do
            why = Shape(il);
            if (why != null) return false;
            using (var sha = SHA256.Create())
            {
                var text = string.Join("\n", il.Select(i => i.opcode.Name + " " + Convert.ToString(i.operand, CultureInfo.InvariantCulture)));
                var hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").Substring(0, 16).ToLowerInvariant();
                ModdingToolkitPlugin.LogSource?.LogInfo("[game fixes] vehicle camera: body check passed, fingerprint " + hash);
            }
            return true;
        }

        private static string Shape(List<CodeInstruction> il)
        {
            bool Field(CodeInstruction i, OpCode op, string name) =>
                i.opcode == op && i.operand is FieldInfo f && f.Name == name && f.DeclaringType == typeof(CameraFocusVehicle);
            bool Float(CodeInstruction i, float v) => i.opcode == OpCodes.Ldc_R4 && i.operand is float x && x == v;
            bool Call(CodeInstruction i, string name) =>
                (i.opcode == OpCodes.Call || i.opcode == OpCodes.Callvirt) && i.operand is MethodInfo c && c.DeclaringType == typeof(Vector3) && c.Name == name;

            int stores = il.Count(i => Field(i, OpCodes.Stfld, "previousPosition"));
            if (stores != 1) return "previousPosition is stored " + stores + " times";
            if (!il.Any(i => Field(i, OpCodes.Ldfld, "previousPosition"))) return "previousPosition is never read";
            int moved = il.Count(i => Field(i, OpCodes.Stfld, "timeSinceMoved"));
            if (moved != 1) return "timeSinceMoved is stored " + moved + " times";
            if (!il.Any(i => Field(i, OpCodes.Stfld, "timeSinceMouseDeltaMoved"))) return "timeSinceMouseDeltaMoved is never stored";
            if (il.Count(i => Float(i, 0.1f)) < 2) return "the 0.1 constants are gone";
            if (il.Count(i => Float(i, -0.7f)) != 1) return "the -0.7 constant isn't there once";
            if (!il.Any(i => Call(i, "Dot"))) return "no Vector3.Dot";
            int magnitude = il.FindIndex(i => Call(i, "get_magnitude"));
            if (magnitude < 0) return "no Vector3.magnitude";
            if (il.FindIndex(i => Float(i, -0.7f)) > il.FindIndex(i => Field(i, OpCodes.Stfld, "previousPosition"))) return "the position is stored before the standing test";
            if (!Enumerable.Range(0, il.Count - 1).Any(n => Call(il[n], "get_magnitude") && Float(il[n + 1], 0.1f))) return "the moved distance isn't compared with 0.1";
            return null;
        }
    }
}
