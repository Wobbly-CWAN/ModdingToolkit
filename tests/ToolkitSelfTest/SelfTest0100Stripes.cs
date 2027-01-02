// ToolkitSelfTest "0.10.0 stripes": a surface shader from a mod's bundle (Shaders/Stripes.shader, the guide's) keeps
// its fog. A 4 m cube 6 m and one 60 m in front of the camera, with thick fog and then without. The game's deferred
// path adds fog itself, whatever the shader holds, so the cubes are read in forward too: there only the shader's own
// fog variant can do it.
using System;
using System.Collections;
using System.Linq;
using ModdingToolkit;
using UnityEngine;

namespace ToolkitSelfTest
{
    public partial class SelfTest
    {
        private static readonly Color St0100Fog = new Color(0.1f, 0.85f, 0.2f, 1f);

        private IEnumerator StripesChecks0100()
        {
            var shader = ModAssets.LoadShader(this, "CwanSelfTest/Stripes");
            // The test DLL only has a 2022.3 shader file.
            if (!shader && Application.unityVersion.StartsWith("2020.", StringComparison.Ordinal))
            {
                Skip("0.10.0 stripes", "no shader file for Unity " + Application.unityVersion);
                yield break;
            }
            Check("0.10.0 stripes: the shader loads", shader);
            // After a world trip the island is in before the player's character is (the section before this one comes back
            // from the empty world): both are taken only once they're there.
            PlayerCharacter body = null;
            CameraFocusPlayerCharacter focus = null;
            Camera cam = null;
            yield return WaitFor(() =>
            {
                body = St0100Body();
                focus = body ? body.GetComponent<CameraFocusPlayerCharacter>() : null;
                cam = ModCameras.All.FirstOrDefault()?.Camera;
                return focus && cam;
            }, 30f);
            Check("0.10.0 stripes: a gameplay camera", cam, cam ? "" : "no gameplay camera after 30 s");
            Check("0.10.0 stripes: the player's camera can be turned", focus,
                focus ? "" : !body ? "no character of the local player after 30 s" : "the character has no CameraFocusPlayerCharacter after 30 s");
            if (!shader || !cam || !focus) yield break;

            var cycle = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            float was = cycle ? ModTime.TimeOfDay : 0f;
            var axis = focus.GetRotationAxis();
            var path = cam.renderingPath;
            var material = new Material(shader);
            GameObject near = null, far = null;
            bool fogOn = true, set = false, fog = false;
            var mode = FogMode.Linear;
            float density = 0f;
            var colour = Color.black;
            // The game writes the fog for each camera before this runs, so the values are set here and put back after.
            var before = ModCameras.OnBeforeRender(this, "0.10.0 stripes", c =>
            {
                fog = RenderSettings.fog; mode = RenderSettings.fogMode; density = RenderSettings.fogDensity; colour = RenderSettings.fogColor;
                set = true;
                RenderSettings.fog = fogOn;
                RenderSettings.fogMode = FogMode.Exponential;
                RenderSettings.fogDensity = 0.05f;   // 95 % fog at 60 m, about a quarter at the near cube
                RenderSettings.fogColor = St0100Fog;
            });
            var after = ModCameras.OnAfterRender(this, "0.10.0 stripes", c =>
            {
                if (!set) return;
                set = false;
                RenderSettings.fog = fog; RenderSettings.fogMode = mode; RenderSettings.fogDensity = density; RenderSettings.fogColor = colour;
            });
            try
            {
                if (cycle) cycle.SetTimeOfDay(90f);
                yield return Wait(3f);
                // The game's camera looks down at the player: looking a little higher, in up to eight directions, until both places are free.
                bool nearOk = false, farOk = false;
                Vector3 nearAt = default, farAt = default;
                string inWay = "";
                for (int turn = 0; turn < 8 && !(nearOk && farOk); turn++)
                {
                    focus.SetRotationAxis(new Vector3(-10f, Mathf.Repeat(axis.y + turn * 45f, 360f), axis.z));
                    yield return Wait(2f);   // the camera glides there
                    nearOk = St0100Place(cam, 6f, new[] { new Vector2(0.28f, 0.68f), new Vector2(0.22f, 0.76f), new Vector2(0.28f, 0.58f), new Vector2(0.18f, 0.68f) }, out nearAt, out var nearHit);
                    farOk = St0100Place(cam, 60f, St0100Far, out farAt, out var farHit);
                    inWay += $" | {turn * 45}: near {(nearOk ? "free" : nearHit)}, far {(farOk ? "free" : farHit)}";
                }
                Info("0.10.0 stripes: looked" + inWay);
                Check("0.10.0 stripes: a clear view to both places", nearOk && farOk, $"near {nearOk}, far {farOk}");
                if (!nearOk || !farOk) yield break;
                near = St0100Cube("near", cam, nearAt, material);
                far = St0100Cube("far", cam, farAt, material);

                var game = cam.actualRenderingPath;
                Info("0.10.0 stripes: the game's camera draws " + game);
                for (int pass = 0; pass < (game == RenderingPath.Forward ? 1 : 2); pass++)
                {
                    string how = "";
                    if (pass == 1)
                    {
                        cam.renderingPath = RenderingPath.Forward;
                        how = ", forced forward";
                    }
                    fogOn = true;
                    yield return Frames(10);
                    Texture2D shot = null;
                    yield return Capture(t => shot = t);
                    var n = St0100Colours(shot, cam, near, 1f);
                    var f = St0100Mean(shot, cam, far);
                    UnityEngine.Object.Destroy(shot);
                    Check("0.10.0 stripes: the near cube shows both stripe colours in fog" + how, n.a >= 0.15f && n.b >= 0.15f,
                        $"first {n.a:0.00}, second {n.b:0.00} of the samples");
                    float off = Mathf.Max(Mathf.Abs(f.r - St0100Fog.r), Mathf.Abs(f.g - St0100Fog.g), Mathf.Abs(f.b - St0100Fog.b));
                    Check("0.10.0 stripes: the far cube is within 15 % of the fog colour" + how, off <= 0.15f, $"{f}, fog {St0100Fog}, off by {off:0.00}");
                    yield return Shot(pass == 0 ? "0100-stripes-fog" : "0100-stripes-fog-forward");

                    fogOn = false;
                    yield return Frames(10);
                    yield return Capture(t => shot = t);
                    var clear = St0100Colours(shot, cam, far, 1.5f);
                    UnityEngine.Object.Destroy(shot);
                    Check("0.10.0 stripes: without fog the far cube shows stripes again" + how, clear.a >= 0.15f && clear.b >= 0.15f,
                        $"first {clear.a:0.00}, second {clear.b:0.00} of the samples");
                    yield return Shot(pass == 0 ? "0100-stripes-clear" : "0100-stripes-clear-forward");
                }
            }
            finally
            {
                if (focus) focus.SetRotationAxis(axis);
                cam.renderingPath = path;
                before.Dispose();
                after.Dispose();
                if (near) UnityEngine.Object.Destroy(near);
                if (far) UnityEngine.Object.Destroy(far);
                UnityEngine.Object.Destroy(material);
                if (cycle) cycle.SetTimeOfDay(was);
            }
        }

        private static PlayerCharacter St0100Body()
        {
            var me = Net.LocalPlayers.FirstOrDefault();
            return me?.GameController != null ? Pm6Character(me) : null;
        }

        // Above the horizon and not far from the middle: fog counts depth, and at the picture's edge 60 m away is less deep.
        private static readonly Vector2[] St0100Far = new[] { 0.82f, 0.88f, 0.76f, 0.7f }.SelectMany(y => new[] { 0.64f, 0.69f, 0.74f }.Select(x => new Vector2(x, y))).ToArray();

        // The first of these screen points where nothing stands between the camera and the cube's front face.
        private static bool St0100Place(Camera cam, float distance, Vector2[] points, out Vector3 at, out string hit)
        {
            var eye = cam.transform.position;
            hit = "";
            foreach (var p in points)
            {
                at = cam.ViewportPointToRay(new Vector3(p.x, p.y, 0f)).GetPoint(distance);
                var front = at - St0100Flat(cam, at) * 2f;
                bool free = true;
                foreach (var up in new[] { -1.5f, 0f, 1.5f })
                    if (Physics.Linecast(eye, front + Vector3.up * up, out var what, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        free = false;
                        hit = $"{what.collider.name} at {what.distance:0} m";
                        break;
                    }
                if (free) return true;
            }
            at = default;
            return false;
        }

        private static Vector3 St0100Flat(Camera cam, Vector3 at) => Vector3.ProjectOnPlane(at - cam.transform.position, Vector3.up).normalized;

        private static GameObject St0100Cube(string name, Camera cam, Vector3 at, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "selftest stripes " + name;
            UnityEngine.Object.Destroy(go.GetComponent<BoxCollider>());
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(St0100Flat(cam, at));
            go.transform.localScale = Vector3.one * 4f;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        // A pixel of the screenshot on the cube's front face, this many metres above its middle.
        private static Color St0100Pixel(Texture2D shot, Camera cam, GameObject cube, float up, int across)
        {
            var front = cube.transform.position - cube.transform.forward * 2f;
            var v = cam.WorldToViewportPoint(front + Vector3.up * up);
            var r = cam.rect;
            return shot.GetPixel((int)((r.x + v.x * r.width) * shot.width) + across, (int)((r.y + v.y * r.height) * shot.height));
        }

        // The shares of the samples down the face that are the first (orange) and the second (blue) stripe colour.
        private static (float a, float b) St0100Colours(Texture2D shot, Camera cam, GameObject cube, float half)
        {
            const int Samples = 81;
            int a = 0, b = 0;
            for (int i = 0; i < Samples; i++)
            {
                var c = St0100Pixel(shot, cam, cube, Mathf.Lerp(-half, half, i / (Samples - 1f)), 0);
                if (c.r > c.b * 1.3f && c.r - c.b > 0.05f) a++;
                else if (c.b > c.r * 1.3f && c.b - c.r > 0.05f) b++;
            }
            return (a / (float)Samples, b / (float)Samples);
        }

        private static Color St0100Mean(Texture2D shot, Camera cam, GameObject cube)
        {
            var sum = new Color(0f, 0f, 0f, 0f);
            for (int i = 0; i < 9; i++)
                for (int across = -4; across <= 4; across += 4)
                    sum += St0100Pixel(shot, cam, cube, -1.2f + 0.3f * i, across);
            return sum / 27f;
        }
    }
}
