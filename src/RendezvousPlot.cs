// RendezvousPlot - KSP 1.12.5 mod that visualizes relative orbital motion
// in the target's LVLH (Local Vertical Local Horizontal) frame.
//
// Renders two plots:
//   - Altitude vs Along-track (radial separation vs in-track arc length)
//   - Cross-track vs Along-track (out-of-plane separation)
//
// Features:
//   - Maneuver-aware (post-burn path drawn dashed)
//   - Relative velocity readout in LVLH (along/alt/cross rates)
//   - Auto-scaled or manual-range plots
//   - Tick marks + km labels on axes
//   - ClickThroughBlocker integration
//
// License: MIT

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using KSP.UI.Screens;
using ClickThroughFix;

namespace RendezvousPlot
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class RendezvousPlotAddon : MonoBehaviour
    {
        // ---- UI state ----
        private bool windowVisible = false;
        private Rect windowRect = new Rect(120, 80, 600, 820);
        private ApplicationLauncherButton appButton;
        private GUIStyle tickLabelStyle;

        // ---- Sampling ----
        private const int SAMPLES = 400;
        private float timeWindowOrbits = 1.5f;
        private float pastFraction = 0.30f;

        // ---- Manual scaling ----
        private bool manualScale = false;
        private string alongRangeStr = "100";
        private string altRangeStr = "50";
        private string crossRangeStr = "50";

        // ---- Plot data ----
        private Vector2[] altAlong;
        private Vector2[] crossAlong;
        private int[] samplePatches;
        private bool[] sampleEclipsed;
        private double currentAlong, currentAlt, currentCross;
        private double currentRateAlong, currentRateAlt, currentRateCross;
        private bool currentIsEclipsed = false;
        private int maneuverCount = 0;
        private bool dataValid = false;
        private string statusMessage = "";

        // ---- Cached bounds & ticks (set during RenderPlots, used during DrawWindow) ----
        private double cachedAlongMin, cachedAlongMax;
        private double cachedAltMin, cachedAltMax;
        private double cachedCrossMin, cachedCrossMax;
        private double[] cachedXTicks = new double[0];
        private double[] cachedAltYTicks = new double[0];
        private double[] cachedCrossYTicks = new double[0];

        // ---- Textures ----
        private Texture2D altPlotTex;
        private Texture2D crossPlotTex;
        private Color[] altBuf;
        private Color[] crossBuf;
        private const int PLOT_W = 560;
        private const int PLOT_ALT_H = 380;
        private const int PLOT_CROSS_H = 220;

        // ---- Colors ----
        private static readonly Color BgColor = new Color(0.02f, 0.02f, 0.05f, 1f);
        private static readonly Color TrailColor = new Color(0.45f, 0.65f, 1.0f, 1f);
        private static readonly Color TrailColorEclipsed = new Color(0.22f, 0.30f, 0.55f, 1f);
        private static readonly Color PostManeuverColor = new Color(0.55f, 0.95f, 0.75f, 1f);
        private static readonly Color PostManeuverColorEclipsed = new Color(0.25f, 0.50f, 0.40f, 1f);
        private static readonly Color ManeuverMarkerColor = new Color(0.95f, 0.4f, 0.9f, 1f);
        private static readonly Color MarkerColor = Color.white;
        private static readonly Color TargetColor = new Color(1f, 0.85f, 0.1f, 1f);
        private static readonly Color AxisColor = new Color(0.25f, 0.25f, 0.30f, 1f);
        private static readonly Color TickColor = new Color(0.35f, 0.35f, 0.40f, 1f);

        // ---- Throttling ----
        private float lastUpdateRealtime = 0f;
        private const float UPDATE_INTERVAL = 0.1f;

        void Start()
        {
            altAlong = new Vector2[SAMPLES];
            crossAlong = new Vector2[SAMPLES];
            samplePatches = new int[SAMPLES];
            sampleEclipsed = new bool[SAMPLES];

            altPlotTex = new Texture2D(PLOT_W, PLOT_ALT_H, TextureFormat.RGBA32, false);
            crossPlotTex = new Texture2D(PLOT_W, PLOT_CROSS_H, TextureFormat.RGBA32, false);
            altPlotTex.filterMode = FilterMode.Point;
            crossPlotTex.filterMode = FilterMode.Point;

            altBuf = new Color[PLOT_W * PLOT_ALT_H];
            crossBuf = new Color[PLOT_W * PLOT_CROSS_H];

            GameEvents.onGUIApplicationLauncherReady.Add(AddAppButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveAppButton);
            if (ApplicationLauncher.Ready) AddAppButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddAppButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(RemoveAppButton);
            RemoveAppButton();
            if (altPlotTex != null) Destroy(altPlotTex);
            if (crossPlotTex != null) Destroy(crossPlotTex);
        }

        // ---- App launcher button ----

        void AddAppButton()
        {
            if (appButton != null) return;
            Texture2D icon = MakeIconTexture();
            appButton = ApplicationLauncher.Instance.AddModApplication(
                () => { windowVisible = true; },
                () => { windowVisible = false; },
                null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW,
                icon);
        }

        void RemoveAppButton()
        {
            if (appButton != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(appButton);
                appButton = null;
            }
        }

        Texture2D MakeIconTexture()
        {
            const int s = 38;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    double dx = (x - s / 2.0) / 14.0;
                    double dy = (y - s / 2.0) / 8.0;
                    double r = dx * dx + dy * dy;
                    Color c = new Color(0.05f, 0.05f, 0.08f, 1f);
                    if (Math.Abs(r - 1.0) < 0.18) c = TrailColor;
                    if (x == s / 2 && y == s / 2) c = MarkerColor;
                    px[y * s + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        // ---- Update loop ----

        void Update()
        {
            if (!windowVisible) return;
            if (Time.realtimeSinceStartup - lastUpdateRealtime > UPDATE_INTERVAL)
            {
                UpdatePlotData();
                lastUpdateRealtime = Time.realtimeSinceStartup;
            }
        }

        void UpdatePlotData()
        {
            dataValid = false;
            statusMessage = "";

            Vessel chaser = FlightGlobals.ActiveVessel;
            if (chaser == null) { statusMessage = "No active vessel."; return; }

            ITargetable tgtRaw = FlightGlobals.fetch.VesselTarget;
            if (tgtRaw == null) { statusMessage = "No target selected."; return; }

            Orbit tgtOrbit = tgtRaw.GetOrbit();
            if (tgtOrbit == null) { statusMessage = "Target has no orbit."; return; }

            if (chaser.orbit.referenceBody != tgtOrbit.referenceBody)
            {
                statusMessage = "Target in different SOI (" +
                    tgtOrbit.referenceBody.bodyName + ").";
                return;
            }

            double t0 = Planetarium.GetUniversalTime();
            double window = tgtOrbit.period * timeWindowOrbits;
            double tStart = t0 - window * pastFraction;

            List<ManeuverNode> nodes = null;
            if (chaser.patchedConicSolver != null &&
                chaser.patchedConicSolver.maneuverNodes != null &&
                chaser.patchedConicSolver.maneuverNodes.Count > 0)
            {
                nodes = chaser.patchedConicSolver.maneuverNodes;
            }
            maneuverCount = nodes != null ? nodes.Count : 0;

            CelestialBody parentBody = tgtOrbit.referenceBody;

            for (int i = 0; i < SAMPLES; i++)
            {
                double t = tStart + (i / (double)(SAMPLES - 1)) * window;

                Orbit useOrbit = chaser.orbit;
                int patchIdx = 0;
                if (nodes != null)
                {
                    for (int n = 0; n < nodes.Count; n++)
                    {
                        if (t < nodes[n].UT) break;
                        if (nodes[n].nextPatch == null) break;
                        if (nodes[n].nextPatch.referenceBody != tgtOrbit.referenceBody)
                        {
                            patchIdx = -1;
                            break;
                        }
                        useOrbit = nodes[n].nextPatch;
                        patchIdx = n + 1;
                    }
                }

                samplePatches[i] = patchIdx;
                if (patchIdx < 0)
                {
                    altAlong[i] = Vector2.zero;
                    crossAlong[i] = Vector2.zero;
                    sampleEclipsed[i] = false;
                }
                else
                {
                    SampleAt(t, tgtOrbit, useOrbit, parentBody, i);
                }
            }

            // Current readout at t0 - position, velocity, and eclipse state
            Vector3d r_c_now = chaser.orbit.getRelativePositionAtUT(t0);
            LVLHMath.ComputeRelativeFull(
                tgtOrbit.getRelativePositionAtUT(t0),
                tgtOrbit.getOrbitalVelocityAtUT(t0),
                r_c_now,
                chaser.orbit.getOrbitalVelocityAtUT(t0),
                out currentAlt, out currentAlong, out currentCross,
                out currentRateAlt, out currentRateAlong, out currentRateCross);
            currentIsEclipsed = IsEclipsed(t0, r_c_now, parentBody);

            dataValid = true;
            RenderPlots();
        }

        void SampleAt(double t, Orbit tgt, Orbit chaser, CelestialBody parent, int i)
        {
            Vector3d r_t = tgt.getRelativePositionAtUT(t);
            Vector3d v_t = tgt.getOrbitalVelocityAtUT(t);
            Vector3d r_c = chaser.getRelativePositionAtUT(t);

            LVLHMath.ComputeRelative(r_t, v_t, r_c,
                out double altitude, out double along, out double cross);

            altAlong[i] = new Vector2((float)along, (float)altitude);
            crossAlong[i] = new Vector2((float)along, (float)cross);
            sampleEclipsed[i] = IsEclipsed(t, r_c, parent);
        }

        /// <summary>
        /// Cylindrical-umbra eclipse check: is the position r_v (relative to parent's
        /// center, in parent's inertial frame) inside the shadow cylinder cast by
        /// parent body away from the sun at time t?
        ///
        /// Approximation ignores:
        ///   - Sun's angular size (no penumbra; sharp boundary)
        ///   - Atmospheric refraction/extinction
        ///   - Shadowing by bodies other than the immediate parent (e.g., Mun-orbiting
        ///     vessel shadowed by Kerbin is NOT detected)
        ///
        /// Returns false if parent has no parent (it's the sun) or geometry is degenerate.
        /// </summary>
        static bool IsEclipsed(double t, Vector3d r_v, CelestialBody parent)
        {
            if (parent == null || parent.orbit == null) return false;

            // Direction from parent's center directly away from the sun.
            // parent.orbit.getRelativePositionAtUT returns parent's pos relative to its
            // own reference body. If parent's reference body is the sun, this is the
            // sun→parent vector, which already points away from the sun.
            // For more deeply nested bodies (e.g., parent is Mun, grandparent is Kerbin,
            // great-grandparent is Sun), this is still useful as a rough approximation
            // but not perfectly accurate.
            Vector3d sunToParent = parent.orbit.getRelativePositionAtUT(t);
            double mag = sunToParent.magnitude;
            if (mag < 1.0) return false;

            Vector3d shadowDir = sunToParent / mag;

            double projLength = Vector3d.Dot(r_v, shadowDir);
            if (projLength <= 0) return false; // on sun side of parent's center

            Vector3d perp = r_v - projLength * shadowDir;
            return perp.magnitude < parent.Radius;
        }

        // ---- Rendering ----

        void RenderPlots()
        {
            double alongMin, alongMax, altMin, altMax, crossMin, crossMax;

            if (manualScale)
            {
                double alongR = ParseRangeMeters(alongRangeStr, 100.0);
                double altR = ParseRangeMeters(altRangeStr, 50.0);
                double crossR = ParseRangeMeters(crossRangeStr, 50.0);
                alongMin = -alongR; alongMax = alongR;
                altMin = -altR; altMax = altR;
                crossMin = -crossR; crossMax = crossR;
            }
            else
            {
                alongMin = double.PositiveInfinity; alongMax = double.NegativeInfinity;
                altMin = double.PositiveInfinity; altMax = double.NegativeInfinity;
                crossMin = double.PositiveInfinity; crossMax = double.NegativeInfinity;

                for (int i = 0; i < SAMPLES; i++)
                {
                    if (samplePatches[i] < 0) continue;
                    if (altAlong[i].x < alongMin) alongMin = altAlong[i].x;
                    if (altAlong[i].x > alongMax) alongMax = altAlong[i].x;
                    if (altAlong[i].y < altMin) altMin = altAlong[i].y;
                    if (altAlong[i].y > altMax) altMax = altAlong[i].y;
                    if (crossAlong[i].y < crossMin) crossMin = crossAlong[i].y;
                    if (crossAlong[i].y > crossMax) crossMax = crossAlong[i].y;
                }

                if (double.IsInfinity(alongMin))
                {
                    alongMin = -1000; alongMax = 1000;
                    altMin = -1000; altMax = 1000;
                    crossMin = -1000; crossMax = 1000;
                }

                // Include origin
                if (0 < alongMin) alongMin = 0;
                if (0 > alongMax) alongMax = 0;
                if (0 < altMin) altMin = 0;
                if (0 > altMax) altMax = 0;
                if (0 < crossMin) crossMin = 0;
                if (0 > crossMax) crossMax = 0;

                double alongPad = Math.Max(500.0, (alongMax - alongMin) * 0.08);
                alongMin -= alongPad; alongMax += alongPad;

                double altPad = Math.Max(50.0, (altMax - altMin) * 0.10);
                altMin -= altPad; altMax += altPad;

                double crossPad = Math.Max(50.0, (crossMax - crossMin) * 0.10);
                crossMin -= crossPad; crossMax += crossPad;
            }

            // Cache for label overlay
            cachedAlongMin = alongMin; cachedAlongMax = alongMax;
            cachedAltMin = altMin; cachedAltMax = altMax;
            cachedCrossMin = crossMin; cachedCrossMax = crossMax;

            cachedXTicks = NiceTicks(alongMin, alongMax, 6);
            cachedAltYTicks = NiceTicks(altMin, altMax, 4);
            cachedCrossYTicks = NiceTicks(crossMin, crossMax, 3);

            // ---- Altitude plot ----
            FillBuffer(altBuf, BgColor);
            DrawTickMarks(altBuf, PLOT_W, PLOT_ALT_H, cachedXTicks, cachedAltYTicks,
                          alongMin, alongMax, altMin, altMax);
            DrawZeroLines(altBuf, PLOT_W, PLOT_ALT_H, alongMin, alongMax, altMin, altMax);
            DrawTrail(altBuf, PLOT_W, PLOT_ALT_H, altAlong, samplePatches, sampleEclipsed,
                      alongMin, alongMax, altMin, altMax,
                      TrailColor, TrailColorEclipsed,
                      PostManeuverColor, PostManeuverColorEclipsed);
            DrawManeuverMarkers(altBuf, PLOT_W, PLOT_ALT_H, altAlong, samplePatches,
                      alongMin, alongMax, altMin, altMax);
            DrawPlus(altBuf, PLOT_W, PLOT_ALT_H, 0, 0,
                     alongMin, alongMax, altMin, altMax, TargetColor, 6);
            DrawDot(altBuf, PLOT_W, PLOT_ALT_H, currentAlong, currentAlt,
                    alongMin, alongMax, altMin, altMax, MarkerColor, 3);
            altPlotTex.SetPixels(altBuf);
            altPlotTex.Apply();

            // ---- Cross plot ----
            FillBuffer(crossBuf, BgColor);
            DrawTickMarks(crossBuf, PLOT_W, PLOT_CROSS_H, cachedXTicks, cachedCrossYTicks,
                          alongMin, alongMax, crossMin, crossMax);
            DrawZeroLines(crossBuf, PLOT_W, PLOT_CROSS_H, alongMin, alongMax, crossMin, crossMax);
            DrawTrail(crossBuf, PLOT_W, PLOT_CROSS_H, crossAlong, samplePatches, sampleEclipsed,
                      alongMin, alongMax, crossMin, crossMax,
                      TrailColor, TrailColorEclipsed,
                      PostManeuverColor, PostManeuverColorEclipsed);
            DrawManeuverMarkers(crossBuf, PLOT_W, PLOT_CROSS_H, crossAlong, samplePatches,
                      alongMin, alongMax, crossMin, crossMax);
            DrawPlus(crossBuf, PLOT_W, PLOT_CROSS_H, 0, 0,
                     alongMin, alongMax, crossMin, crossMax, TargetColor, 6);
            DrawDot(crossBuf, PLOT_W, PLOT_CROSS_H, currentAlong, currentCross,
                    alongMin, alongMax, crossMin, crossMax, MarkerColor, 3);
            crossPlotTex.SetPixels(crossBuf);
            crossPlotTex.Apply();
        }

        static void FillBuffer(Color[] buf, Color c)
        {
            for (int i = 0; i < buf.Length; i++) buf[i] = c;
        }

        static void DrawZeroLines(Color[] buf, int w, int h,
            double xMin, double xMax, double yMin, double yMax)
        {
            if (yMin < 0 && yMax > 0)
            {
                int py = (int)((0 - yMin) / (yMax - yMin) * h);
                if (py >= 0 && py < h)
                    for (int x = 0; x < w; x++) buf[py * w + x] = AxisColor;
            }
            if (xMin < 0 && xMax > 0)
            {
                int px = (int)((0 - xMin) / (xMax - xMin) * w);
                if (px >= 0 && px < w)
                    for (int y = 0; y < h; y++) buf[y * w + px] = AxisColor;
            }
        }

        // Tick marks: 5px long at bottom edge (X ticks) and left edge (Y ticks).
        static void DrawTickMarks(Color[] buf, int w, int h,
            double[] xTicks, double[] yTicks,
            double xMin, double xMax, double yMin, double yMax)
        {
            const int TICK_LEN = 5;
            foreach (double t in xTicks)
            {
                int px = (int)((t - xMin) / (xMax - xMin) * w);
                if (px < 0 || px >= w) continue;
                for (int dy = 0; dy < TICK_LEN; dy++) Plot(buf, w, h, px, dy, TickColor);
                for (int dy = 0; dy < TICK_LEN; dy++) Plot(buf, w, h, px, h - 1 - dy, TickColor);
            }
            foreach (double t in yTicks)
            {
                int py = (int)((t - yMin) / (yMax - yMin) * h);
                if (py < 0 || py >= h) continue;
                for (int dx = 0; dx < TICK_LEN; dx++) Plot(buf, w, h, dx, py, TickColor);
                for (int dx = 0; dx < TICK_LEN; dx++) Plot(buf, w, h, w - 1 - dx, py, TickColor);
            }
        }

        static void DrawTrail(Color[] buf, int w, int h, Vector2[] pts, int[] patches,
            bool[] eclipsed,
            double xMin, double xMax, double yMin, double yMax,
            Color solidColor, Color solidColorEclipsed,
            Color dashedColor, Color dashedColorEclipsed)
        {
            double sx = w / (xMax - xMin);
            double sy = h / (yMax - yMin);
            for (int i = 1; i < pts.Length; i++)
            {
                if (patches[i] < 0 || patches[i - 1] < 0) continue;

                int x0 = (int)((pts[i - 1].x - xMin) * sx);
                int y0 = (int)((pts[i - 1].y - yMin) * sy);
                int x1 = (int)((pts[i].x - xMin) * sx);
                int y1 = (int)((pts[i].y - yMin) * sy);

                bool isPostManeuver = patches[i] > 0;
                bool isEclipsed = eclipsed[i];

                Color c;
                if (isPostManeuver)
                    c = isEclipsed ? dashedColorEclipsed : dashedColor;
                else
                    c = isEclipsed ? solidColorEclipsed : solidColor;

                DrawLine(buf, w, h, x0, y0, x1, y1, c, isPostManeuver);
            }
        }

        static void DrawManeuverMarkers(Color[] buf, int w, int h, Vector2[] pts, int[] patches,
            double xMin, double xMax, double yMin, double yMax)
        {
            double sx = w / (xMax - xMin);
            double sy = h / (yMax - yMin);
            for (int i = 1; i < pts.Length; i++)
            {
                if (patches[i] == patches[i - 1]) continue;
                if (patches[i] < 0 || patches[i - 1] < 0) continue;
                int px = (int)((pts[i].x - xMin) * sx);
                int py = (int)((pts[i].y - yMin) * sy);
                DrawDiamond(buf, w, h, px, py, 4, ManeuverMarkerColor);
            }
        }

        static void DrawDiamond(Color[] buf, int w, int h, int cx, int cy, int radius, Color c)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                int span = radius - Math.Abs(dy);
                for (int dx = -span; dx <= span; dx++)
                    Plot(buf, w, h, cx + dx, cy + dy, c);
            }
        }

        static void DrawDot(Color[] buf, int w, int h,
            double mx, double my,
            double xMin, double xMax, double yMin, double yMax,
            Color c, int radius)
        {
            int px = (int)((mx - xMin) / (xMax - xMin) * w);
            int py = (int)((my - yMin) / (yMax - yMin) * h);
            int r2 = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int yy = py + dy;
                if (yy < 0 || yy >= h) continue;
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > r2) continue;
                    int xx = px + dx;
                    if (xx < 0 || xx >= w) continue;
                    buf[yy * w + xx] = c;
                }
            }
        }

        static void DrawPlus(Color[] buf, int w, int h,
            double mx, double my,
            double xMin, double xMax, double yMin, double yMax,
            Color c, int armLength)
        {
            int px = (int)((mx - xMin) / (xMax - xMin) * w);
            int py = (int)((my - yMin) / (yMax - yMin) * h);
            for (int d = -armLength; d <= armLength; d++)
            {
                if (py >= 0 && py < h && px + d >= 0 && px + d < w)
                    buf[py * w + (px + d)] = c;
                if (px >= 0 && px < w && py + d >= 0 && py + d < h)
                    buf[(py + d) * w + px] = c;
            }
        }

        static void DrawLine(Color[] buf, int w, int h,
            int x0, int y0, int x1, int y1, Color c, bool dashed = false)
        {
            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            int safety = (dx + dy) * 4 + 8;
            int step = 0;
            const int DASH_PERIOD = 10;
            const int DASH_ON = 5;
            while (safety-- > 0)
            {
                bool drawPixel = !dashed || ((step % DASH_PERIOD) < DASH_ON);
                if (drawPixel)
                {
                    Plot(buf, w, h, x0, y0, c);
                    Plot(buf, w, h, x0 + 1, y0, c);
                    Plot(buf, w, h, x0, y0 + 1, c);
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
                step++;
            }
        }

        static void Plot(Color[] buf, int w, int h, int x, int y, Color c)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return;
            buf[y * w + x] = c;
        }

        // Compute nice round tick values within [min, max] aiming for ~targetCount ticks.
        static double[] NiceTicks(double min, double max, int targetCount)
        {
            if (max <= min || targetCount < 2) return new double[0];
            double range = max - min;
            double roughStep = range / targetCount;
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(roughStep)));
            double normalized = roughStep / magnitude;
            double step;
            if (normalized < 1.5) step = 1;
            else if (normalized < 3) step = 2;
            else if (normalized < 7) step = 5;
            else step = 10;
            step *= magnitude;

            double first = Math.Ceiling(min / step) * step;
            var ticks = new List<double>();
            for (double t = first; t <= max + step * 0.0001; t += step)
                ticks.Add(t);
            return ticks.ToArray();
        }

        // ---- GUI ----

        void OnGUI()
        {
            if (!windowVisible) return;
            GUI.skin = HighLogic.Skin;
            if (tickLabelStyle == null)
            {
                tickLabelStyle = new GUIStyle(GUI.skin.label);
                tickLabelStyle.fontSize = 10;
                tickLabelStyle.normal.textColor = new Color(0.75f, 0.78f, 0.82f);
                tickLabelStyle.alignment = TextAnchor.MiddleCenter;
                tickLabelStyle.padding = new RectOffset(0, 0, 0, 0);
                tickLabelStyle.margin = new RectOffset(0, 0, 0, 0);
            }
            windowRect = ClickThruBlocker.GUILayoutWindow(GetInstanceID(), windowRect,
                DrawWindow, "Rocket | Target Track");
        }

        void DrawWindow(int id)
        {
            GUILayout.BeginVertical();

            if (!dataValid)
            {
                GUILayout.Space(20);
                GUILayout.Label(string.IsNullOrEmpty(statusMessage)
                    ? "Acquiring data..."
                    : statusMessage);
                GUILayout.Space(40);
            }
            else
            {
                // ---- Altitude plot + labels ----
                GUILayout.Label("Altitude");
                GUILayout.Box(altPlotTex,
                    GUILayout.Width(PLOT_W), GUILayout.Height(PLOT_ALT_H));
                Rect altRect = GUILayoutUtility.GetLastRect();
                DrawAxisLabels(altRect, cachedXTicks, cachedAltYTicks,
                    cachedAlongMin, cachedAlongMax, cachedAltMin, cachedAltMax);

                GUILayout.Label(string.Format(
                    "Along: {0,12} km    Alt: {1,10} km",
                    FormatKm(currentAlong), FormatKm(currentAlt)));

                GUILayout.Space(6);

                // ---- Cross plot + labels ----
                GUILayout.Label("Top-Down");
                GUILayout.Box(crossPlotTex,
                    GUILayout.Width(PLOT_W), GUILayout.Height(PLOT_CROSS_H));
                Rect crossRect = GUILayoutUtility.GetLastRect();
                DrawAxisLabels(crossRect, cachedXTicks, cachedCrossYTicks,
                    cachedAlongMin, cachedAlongMax, cachedCrossMin, cachedCrossMax);

                GUILayout.Label(string.Format(
                    "Along: {0,12} km    Cross: {1,10} km",
                    FormatKm(currentAlong), FormatKm(currentCross)));

                GUILayout.Space(4);

                // ---- Relative velocity readout ----
                GUILayout.Label(string.Format(
                    "Rate (m/s)   Along: {0,8}    Alt: {1,8}    Cross: {2,8}{3}",
                    FormatMs(currentRateAlong),
                    FormatMs(currentRateAlt),
                    FormatMs(currentRateCross),
                    currentIsEclipsed ? "   [in shadow]" : ""));

                if (maneuverCount > 0)
                {
                    GUILayout.Label(string.Format(
                        "Predicted path after {0} maneuver{1} shown dashed (green).",
                        maneuverCount, maneuverCount == 1 ? "" : "s"));
                }
            }

            GUILayout.Space(8);

            // ---- Window slider ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("Window:", GUILayout.Width(70));
            timeWindowOrbits = GUILayout.HorizontalSlider(
                timeWindowOrbits, 0.25f, 4.0f, GUILayout.Width(220));
            GUILayout.Label(string.Format("{0:F2} orbits", timeWindowOrbits),
                GUILayout.Width(90));
            GUILayout.EndHorizontal();

            // ---- Past frac slider ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("Past frac:", GUILayout.Width(70));
            pastFraction = GUILayout.HorizontalSlider(
                pastFraction, 0f, 1f, GUILayout.Width(220));
            GUILayout.Label(string.Format("{0:F2}", pastFraction),
                GUILayout.Width(90));
            GUILayout.EndHorizontal();

            // ---- Manual scale ----
            GUILayout.Space(4);
            manualScale = GUILayout.Toggle(manualScale, " Manual scale (±range, km)");
            if (manualScale)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Along:", GUILayout.Width(50));
                alongRangeStr = GUILayout.TextField(alongRangeStr, GUILayout.Width(70));
                GUILayout.Label("Alt:", GUILayout.Width(35));
                altRangeStr = GUILayout.TextField(altRangeStr, GUILayout.Width(70));
                GUILayout.Label("Cross:", GUILayout.Width(50));
                crossRangeStr = GUILayout.TextField(crossRangeStr, GUILayout.Width(70));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();

            if (GUI.Button(new Rect(windowRect.width - 22, 4, 18, 18), "x"))
                windowVisible = false;

            GUI.DragWindow();
        }

        // Overlay numeric labels on top of the plot at the tick positions.
        void DrawAxisLabels(Rect plotRect, double[] xTicks, double[] yTicks,
            double xMin, double xMax, double yMin, double yMax)
        {
            if (xMax <= xMin || yMax <= yMin) return;

            // X labels: just above the bottom edge of the plot, inside the plot box
            foreach (double t in xTicks)
            {
                float px = plotRect.x + (float)((t - xMin) / (xMax - xMin) * plotRect.width);
                Rect r = new Rect(px - 30, plotRect.yMax - 16, 60, 14);
                GUI.Label(r, FormatKmShort(t), tickLabelStyle);
            }

            // Y labels: just inside the left edge of the plot.
            // GUI y increases downward; texture y increases upward.
            foreach (double t in yTicks)
            {
                float yFromBottom = (float)((t - yMin) / (yMax - yMin) * plotRect.height);
                float guiY = plotRect.yMax - yFromBottom;
                Rect r = new Rect(plotRect.x + 4, guiY - 7, 50, 14);
                var oldAlign = tickLabelStyle.alignment;
                tickLabelStyle.alignment = TextAnchor.MiddleLeft;
                GUI.Label(r, FormatKmShort(t), tickLabelStyle);
                tickLabelStyle.alignment = oldAlign;
            }
        }

        static string FormatKm(double meters)
        {
            return (meters / 1000.0).ToString("F2", CultureInfo.InvariantCulture);
        }

        static string FormatKmShort(double meters)
        {
            double km = meters / 1000.0;
            string fmt = Math.Abs(km) >= 100 ? "F0" : (Math.Abs(km) >= 10 ? "F0" : "F1");
            return km.ToString(fmt, CultureInfo.InvariantCulture);
        }

        static string FormatMs(double mps)
        {
            return mps.ToString("F2", CultureInfo.InvariantCulture);
        }

        static double ParseRangeMeters(string s, double defaultKm)
        {
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture,
                out double v) && v > 0)
                return v * 1000.0;
            return defaultKm * 1000.0;
        }
    }

    /// <summary>
    /// Math for projecting chaser position/velocity into target's LVLH (Hill) frame.
    /// </summary>
    public static class LVLHMath
    {
        /// <summary>
        /// Position-only version (used in the inner sample loop).
        /// See ComputeRelativeFull for full documentation of axes & sign conventions.
        /// </summary>
        public static void ComputeRelative(
            Vector3d r_t, Vector3d v_t, Vector3d r_c,
            out double altitude, out double along, out double cross)
        {
            double r_t_mag = r_t.magnitude;
            if (r_t_mag < 1e-6)
            {
                altitude = along = cross = 0.0;
                return;
            }

            Vector3d xhat = r_t / r_t_mag;
            Vector3d hVec = Vector3d.Cross(r_t, v_t);
            double hMag = hVec.magnitude;
            if (hMag < 1e-6)
            {
                altitude = along = cross = 0.0;
                return;
            }
            Vector3d zhat = hVec / hMag;
            Vector3d yhat = Vector3d.Cross(zhat, xhat);

            cross = Vector3d.Dot(r_c, zhat);
            Vector3d r_c_inplane = r_c - cross * zhat;
            altitude = r_c_inplane.magnitude - r_t_mag;

            double xComp = Vector3d.Dot(xhat, r_c_inplane);
            double yComp = Vector3d.Dot(yhat, r_c_inplane);
            double theta = Math.Atan2(yComp, xComp);
            along = theta * r_t_mag;
        }

        /// <summary>
        /// Computes relative position AND velocity of chaser in target's LVLH frame.
        ///
        /// Frame (RSW / Hill):
        ///   x̂ = r_t / |r_t|                  (radial outward)
        ///   ẑ = (r_t × v_t) / |r_t × v_t|    (orbit normal)
        ///   ŷ = ẑ × x̂                        (along-track, prograde)
        ///
        /// Position outputs (meters):
        ///   altitude = |r_c projected into target's orbital plane| - |r_t|
        ///   along    = signed angular separation × |r_t|
        ///   cross    = (r_c - r_t) · ẑ
        ///
        /// Velocity outputs (m/s) - rate of change *as observed in the rotating LVLH frame*:
        ///   vAlt   = component of v_rel_rotating along x̂  (positive = altitude increasing)
        ///   vAlong = component of v_rel_rotating along ŷ  (positive = chaser moving prograde of target)
        ///   vCross = component of v_rel_rotating along ẑ
        ///
        /// v_rel_rotating = (v_c - v_t) - ω × (r_c - r_t)
        /// where ω = (r_t × v_t) / |r_t|²  is the angular velocity of the LVLH frame.
        /// </summary>
        public static void ComputeRelativeFull(
            Vector3d r_t, Vector3d v_t, Vector3d r_c, Vector3d v_c,
            out double altitude, out double along, out double cross,
            out double vAlt, out double vAlong, out double vCross)
        {
            double r_t_mag = r_t.magnitude;
            if (r_t_mag < 1e-6)
            {
                altitude = along = cross = vAlt = vAlong = vCross = 0.0;
                return;
            }

            Vector3d xhat = r_t / r_t_mag;
            Vector3d hVec = Vector3d.Cross(r_t, v_t);
            double hMag = hVec.magnitude;
            if (hMag < 1e-6)
            {
                altitude = along = cross = vAlt = vAlong = vCross = 0.0;
                return;
            }
            Vector3d zhat = hVec / hMag;
            Vector3d yhat = Vector3d.Cross(zhat, xhat);

            // Position
            cross = Vector3d.Dot(r_c, zhat);
            Vector3d r_c_inplane = r_c - cross * zhat;
            altitude = r_c_inplane.magnitude - r_t_mag;

            double xComp = Vector3d.Dot(xhat, r_c_inplane);
            double yComp = Vector3d.Dot(yhat, r_c_inplane);
            double theta = Math.Atan2(yComp, xComp);
            along = theta * r_t_mag;

            // Velocity in rotating LVLH frame
            Vector3d omega = hVec / (r_t_mag * r_t_mag);
            Vector3d r_rel = r_c - r_t;
            Vector3d v_rel_inertial = v_c - v_t;
            Vector3d v_rel_rot = v_rel_inertial - Vector3d.Cross(omega, r_rel);

            vAlt = Vector3d.Dot(v_rel_rot, xhat);
            vAlong = Vector3d.Dot(v_rel_rot, yhat);
            vCross = Vector3d.Dot(v_rel_rot, zhat);
        }
    }
}
