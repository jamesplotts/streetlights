using System;
using System.Collections.Generic;
using Effects;
using Game;
using Helpers;
using UnityEngine;

namespace Streetlights
{
    // Spawns and manages all streetlight poles across the map, switches them on at dusk and
    // off at dawn via ClockDriver.ScheduleByLightLevel, and pools real Unity Spot lights on
    // the nearest poles to the camera so the ground pools are bright with zero URP flicker.
    internal sealed class StreetlightManager : MonoBehaviour
    {
        private sealed class PoleInstance
        {
            public GameObject Go;
            public Vector3 GamePos;        // pole base in game coordinates
            public Vector3 SpotGamePos;    // spotlight origin in game coordinates (under the exposed globe)
            public Quaternion SpotRot;     // downward aim slightly forward into the corner/crossing
            public LampKind Kind;
        }

        // Local spotlight origin & aim inside streetlight-pole.obj (Unity coords: +Y up, +Z forward)
        // Exposed teardrop globe spans Y = 6.94..7.44 at Z = 2.40; place Spot just under the globe
        // aimed nearly straight down (85 deg pitch -> 5 deg forward into the intersection/crossing).
        private static readonly Vector3 SpotLocalOffset = new Vector3(0f, 6.92f, 2.40f);
        private static readonly Quaternion SpotLocalPitch = Quaternion.Euler(85f, 0f, 0f);
        private static readonly Color WarmTungsten = new Color(1.0f, 0.85f, 0.56f);
        private const float BaseSpotIntensity = 65f;

        private Transform _root;
        private RoadNet _net;
        private readonly List<PoleInstance> _poles = new List<PoleInstance>();
        private readonly List<Light> _spotPool = new List<Light>();

        private IDisposable _clockHandle;
        private bool _subscribedClock;
        private bool _driverDark;
        private float _level;          // 0..1 smooth dusk/dawn warm-up
        private float _appliedLevel = -1f;
        private float _appliedBrightness = -1f;

        private int _lastPathCount = -1;
        private int _appliedLayoutVersion = -1;
        private int _appliedVisualVersion = -1;
        private float _nextCheck;
        private float _nextPoolUpdate;
        private float _nextNightPoll;
        private bool _isDark;

        private static Settings S => Settings.Current;

        private void Start()
        {
            var go = new GameObject("Streetlights Root");
            go.transform.position = Vector3.zero;
            if (WorldTransformer.TryGetShared(out WorldTransformer wt) && wt != null)
                wt.AddObjectToMove(go.transform);
            else
                go.transform.position = WorldTransformer.GameToWorld(Vector3.zero);
            _root = go.transform;
        }

        private void OnDestroy()
        {
            ClearPoles();
            ClearPool();
            _clockHandle?.Dispose();
            _clockHandle = null;
            if (_root != null)
            {
                if (WorldTransformer.TryGetShared(out WorldTransformer wt) && wt != null)
                    wt.RemoveObjectToMove(_root);
                Destroy(_root.gameObject);
                _root = null;
            }
            LampModels.Unload();
        }

        private void Update()
        {
            try
            {
                if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                    && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                    && Input.GetKeyDown(KeyCode.L))
                {
                    S.Enabled = !S.Enabled;
                    Settings.Version++;
                    Settings.Save();
                    global::Console.Log($"Streetlights: {(S.Enabled ? "on" : "off")}.");
                }

                if (!S.Enabled)
                {
                    if (_poles.Count > 0)
                    {
                        ClearPoles();
                        DisableAllPoolLights();
                    }
                    return;
                }

                if (!Prepare())
                    return;

                float dt = Mathf.Min(Time.deltaTime, 0.1f);
                TickLighting(dt);
            }
            catch (Exception e)
            {
                ModEntry.Log?.Error("Streetlights: " + e);
            }
        }

        private bool Prepare()
        {
            if (!_subscribedClock)
                TrySubscribeClock();

            bool layoutDirty = _appliedLayoutVersion != Settings.Version;
            float now = Time.realtimeSinceStartup;
            if (!layoutDirty && now < _nextCheck)
                return _poles.Count > 0;
            _nextCheck = now + 8f;

            if (!LampModels.TryLoad())
            {
                _nextCheck = now + 1f;
                return false;
            }

            int pathCount = RoadNet.RoadPaths().Count;
            if (pathCount == 0)
            {
                _nextCheck = now + 1f;
                return false;
            }

            if (_net == null || pathCount != _lastPathCount)
            {
                _lastPathCount = pathCount;
                _net = RoadNet.Build(pathCount);
                layoutDirty = true;
            }

            if (layoutDirty)
            {
                _appliedLayoutVersion = Settings.Version;
                RebuildPoles();
                _appliedLevel = -1f;
                _nextPoolUpdate = 0f;
            }

            return _poles.Count > 0;
        }

        private void TrySubscribeClock()
        {
            ClockDriver drv = ClockDriver.Instance;
            if (drv == null)
                return;
            _subscribedClock = true;
            // Same light-level thresholds as Railroader's native NightLightController (0.7 on / 0.8 off)
            _clockHandle = drv.ScheduleByLightLevel(0.70f, 0.80f, 0.0005f, on =>
            {
                _driverDark = on;
                RefreshDarkState();
            });
            RefreshDarkState();
            _level = (_isDark || S.AlwaysOn) ? 1f : 0f;
        }

        private void RefreshDarkState()
        {
            if (_subscribedClock)
            {
                _isDark = _driverDark;
                return;
            }
            try
            {
                float hour = TimeWeather.Now.Hours;
                _isDark = hour >= 19.25f || hour < 5.75f;
            }
            catch
            {
                _isDark = false;
            }
        }

        private void RebuildPoles()
        {
            ClearPoles();
            if (_net == null || !LampModels.Ready || _root == null)
                return;

            List<LampPlacement> placements = _net.ComputePlacements(
                S.StreetCorners, S.RailroadCrossings, out int crossingCount, out int cornerCount);

            Terrain[] terrains = Terrain.activeTerrains;

            for (int i = 0; i < placements.Count; i++)
            {
                LampPlacement p = placements[i];
                Vector3 grounded = GroundPosition(p.Pos, terrains);
                Quaternion rot = Quaternion.LookRotation(p.AimDir, Vector3.up);

                var go = new GameObject(p.Kind == LampKind.Crossing
                    ? $"Streetlight_Crossing_{i}"
                    : $"Streetlight_Corner_{i}")
                {
                    layer = LampModels.Layer
                };
                go.transform.SetParent(_root, false);
                go.transform.localPosition = grounded;
                go.transform.localRotation = rot;

                go.AddComponent<MeshFilter>().sharedMesh = LampModels.PoleMesh.Mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = LampModels.SharedMaterials;

                Vector3 spotGamePos = grounded + rot * SpotLocalOffset;
                Quaternion spotRot = rot * SpotLocalPitch;

                _poles.Add(new PoleInstance
                {
                    Go = go,
                    GamePos = grounded,
                    SpotGamePos = spotGamePos,
                    SpotRot = spotRot,
                    Kind = p.Kind
                });
            }

            ModEntry.Log?.Info($"Streetlights: placed {_poles.Count} poles ({cornerCount} street corners, {crossingCount} railroad crossings).");
        }

        // Samples terrain / road surface height at the pole's XZ so the pole base sits cleanly on the ground.
        private static Vector3 GroundPosition(Vector3 gamePos, Terrain[] terrains)
        {
            Vector3 world = WorldTransformer.GameToWorld(gamePos);
            float baseY = world.y;
            float bestY = baseY;
            bool found = false;

            if (terrains != null)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null || t.terrainData == null)
                        continue;
                    Vector3 tp = t.transform.position;
                    Vector3 sz = t.terrainData.size;
                    if (world.x >= tp.x && world.x <= tp.x + sz.x && world.z >= tp.z && world.z <= tp.z + sz.z)
                    {
                        float ty = t.SampleHeight(world) + tp.y;
                        if (Mathf.Abs(ty - baseY) <= 5f)
                        {
                            bestY = ty;
                            found = true;
                        }
                        break;
                    }
                }
            }

            // Also check a short downward raycast to catch bridge approaches or raised roadbeds,
            // ignoring anything significantly above the road (like roofs or tree canopies).
            if (Physics.Raycast(new Vector3(world.x, baseY + 2.5f, world.z), Vector3.down, out RaycastHit hit, 8f))
            {
                if (Mathf.Abs(hit.point.y - baseY) <= 3.5f && (!found || hit.point.y > bestY - 0.5f))
                {
                    bestY = hit.point.y;
                    found = true;
                }
            }

            if (found)
            {
                float dy = bestY - baseY;
                return new Vector3(gamePos.x, gamePos.y + dy, gamePos.z);
            }
            return gamePos;
        }

        private void TickLighting(float dt)
        {
            float now = Time.realtimeSinceStartup;
            if (!_subscribedClock && now >= _nextNightPoll)
            {
                _nextNightPoll = now + 1f;
                RefreshDarkState();
            }

            float target = (_isDark || S.AlwaysOn) ? 1f : 0f;
            if (Mathf.Abs(_level - target) > 0.001f)
                _level = Mathf.MoveTowards(_level, target, dt * 0.9f);

            bool visualChanged = _appliedVisualVersion != Settings.VisualVersion;
            if (visualChanged)
                _appliedVisualVersion = Settings.VisualVersion;

            if (visualChanged || Mathf.Abs(_level - _appliedLevel) > 0.005f || Mathf.Abs(S.Brightness - _appliedBrightness) > 0.005f)
            {
                _appliedLevel = _level;
                _appliedBrightness = S.Brightness;
                LampModels.SetEmission(_level, S.Brightness);
                _nextPoolUpdate = 0f;
            }

            if (_level <= 0.01f)
            {
                DisableAllPoolLights();
                return;
            }

            if (now >= _nextPoolUpdate)
            {
                _nextPoolUpdate = now + 0.15f;
                UpdateSpotPool();
            }
        }

        private void UpdateSpotPool()
        {
            Camera cam = Camera.main;
            if (cam == null || _root == null)
            {
                DisableAllPoolLights();
                return;
            }

            int maxLights = Mathf.Clamp(S.MaxActiveLights, 0, 64);
            EnsurePoolSize(maxLights);
            if (maxLights == 0)
            {
                DisableAllPoolLights();
                return;
            }

            Vector3 camGame = WorldTransformer.WorldToGame(cam.transform.position);
            float maxDist = Mathf.Clamp(S.LightDistance, 80f, 500f);
            float maxDistSq = maxDist * maxDist;
            float fadeStart = maxDist * 0.80f;

            // Gather poles within LightDistance and pick the nearest `maxLights`.
            var nearby = new List<(int idx, float distSq)>(64);
            for (int i = 0; i < _poles.Count; i++)
            {
                Vector3 d = _poles[i].GamePos - camGame;
                float sq = d.x * d.x + d.z * d.z;
                if (sq <= maxDistSq)
                    nearby.Add((i, sq));
            }

            nearby.Sort((a, b) => a.distSq.CompareTo(b.distSq));
            int count = Mathf.Min(nearby.Count, maxLights);
            float peakIntensity = BaseSpotIntensity * Mathf.Clamp(S.Brightness, 0.1f, 3.0f) * _level;
            float range = Mathf.Clamp(S.LightRange, 12f, 50f);

            for (int i = 0; i < count; i++)
            {
                PoleInstance pole = _poles[nearby[i].idx];
                float dist = Mathf.Sqrt(nearby[i].distSq);
                float fade = dist <= fadeStart ? 1f : Mathf.Clamp01((maxDist - dist) / Mathf.Max(1f, maxDist - fadeStart));

                Light light = _spotPool[i];
                Transform lt = light.transform;
                lt.localPosition = pole.SpotGamePos;
                lt.localRotation = pole.SpotRot;

                light.range = range;
                light.intensity = peakIntensity * fade;
                light.enabled = light.intensity > 0.05f;
            }

            for (int i = count; i < _spotPool.Count; i++)
            {
                if (_spotPool[i] != null)
                    _spotPool[i].enabled = false;
            }
        }

        private void EnsurePoolSize(int target)
        {
            while (_spotPool.Count < target)
            {
                var go = new GameObject($"Streetlight_Spot_{_spotPool.Count}")
                {
                    layer = LampModels.Layer
                };
                go.transform.SetParent(_root, false);
                var spot = go.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = WarmTungsten;
                spot.spotAngle = 118f;
                spot.innerSpotAngle = 56f;
                spot.range = S.LightRange;
                spot.intensity = 0f;
                spot.shadows = LightShadows.None;
                spot.enabled = false;
                _spotPool.Add(spot);
            }
        }

        private void DisableAllPoolLights()
        {
            for (int i = 0; i < _spotPool.Count; i++)
            {
                if (_spotPool[i] != null && _spotPool[i].enabled)
                    _spotPool[i].enabled = false;
            }
        }

        private void ClearPoles()
        {
            for (int i = 0; i < _poles.Count; i++)
                if (_poles[i].Go != null)
                    Destroy(_poles[i].Go);
            _poles.Clear();
        }

        private void ClearPool()
        {
            for (int i = 0; i < _spotPool.Count; i++)
                if (_spotPool[i] != null)
                    Destroy(_spotPool[i].gameObject);
            _spotPool.Clear();
        }
    }
}
