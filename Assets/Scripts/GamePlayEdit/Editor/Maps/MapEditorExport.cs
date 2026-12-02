using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EverWind.MapEditing
{
    public static class MapEditorExport
    {
        public const string MapsFolder = "Assets/Scripts/GamePlayEdit/Maps";
        public static string ContentPath => Path.GetFullPath("EverWindServer/LoginServer/Content/GameData.ewdata");
        static string F(float n) => n.ToString("R", CultureInfo.InvariantCulture);
        static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);

        static bool IsGroundOverlay(Collider collider)
        {
            return collider is MeshCollider mesh && IsGroundOverlay(mesh.sharedMesh);
        }

        static bool IsGroundOverlay(Mesh mesh)
        {
            if (mesh == null) return false;
            string name = mesh.name;
            return name.StartsWith("rpgpp_lt_terrain_path_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("rpgpp_lt_wood_path_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("rpgpp_lt_terrain_sand_", StringComparison.OrdinalIgnoreCase);
        }

        public static HashSet<int> Definitions(string file, MapPlacementKind kind)
        {
            string prefix = kind == MapPlacementKind.Monster ? "monster" : "resource";
            var ids = new HashSet<int>();
            foreach (string line in File.ReadLines(file))
            {
                string[] p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length > 1 && p[0] == prefix && int.TryParse(p[1], out int id)) ids.Add(id);
            }
            return ids;
        }

        public static Bounds LandBounds(MapAuthoring map)
            => BoundsOf(Ground(map));

        static Bounds BoundsOf(Collider[] colliders)
        {
            Bounds result = colliders[0].bounds;
            foreach (var c in colliders) result.Encapsulate(c.bounds);
            return result;
        }

        static Collider[] Ground(MapAuthoring map)
        {
            if (map == null || map.Land == null) throw new InvalidOperationException("Land 루트를 지정하세요.");
            var list = map.Land.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger).ToArray();
            if (list.Length == 0) throw new InvalidOperationException("Land에 활성 Collider가 필요합니다.");
            return list.Concat(map.GetComponentsInChildren<Collider>()
                .Where(c => c.enabled && !c.isTrigger && !c.transform.IsChildOf(map.Land) &&
                    !IsEntityPlacement(c.transform) && IsGroundOverlay(c))).ToArray();
        }

        public static bool GroundPoint(MapAuthoring map, Ray ray, out Vector3 point)
            => GroundPoint(Ground(map), ray, out point);

        static bool GroundPoint(Collider[] ground, Ray ray, out Vector3 point)
        {
            point = default;
            float closest = float.MaxValue;
            foreach (var c in ground)
                if (c.Raycast(ray, out RaycastHit hit, 100000) && hit.distance < closest &&
                    (hit.normal.y >= .5f || !IsGroundOverlay(c)))
                { closest = hit.distance; point = hit.point; }
            return closest < float.MaxValue;
        }

        public static float Height(MapAuthoring map, Vector3 at)
        {
            var ground = Ground(map);
            return Height(ground, BoundsOf(ground).max.y + 100, at);
        }

        static float Height(Collider[] ground, float rayY, Vector3 at)
        {
            var ray = new Ray(new Vector3(at.x, rayY, at.z), Vector3.down);
            if (!GroundPoint(ground, ray, out Vector3 point))
                throw new InvalidOperationException($"Land가 없는 위치입니다: X={at.x}, Z={at.z}. 높이 영역이나 배치를 확인하세요.");
            return point.y;
        }

        static bool IsEntityPlacement(Transform transform) =>
            transform.GetComponentInParent<MapPlacement>() is MapPlacement marker && marker.Kind != MapPlacementKind.Decoration;

        static IEnumerable<Bounds> WallBounds(MapAuthoring map)
        {
            var solids = map.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger &&
                !c.transform.IsChildOf(map.Land) && !IsEntityPlacement(c.transform) && !IsGroundOverlay(c)).ToArray();
            var solidTransforms = new HashSet<Transform>(solids.Select(c => c.transform));
            foreach (var solid in solids) yield return solid.bounds;

            // 고정 외형에 이동용 Collider가 없으면 메시의 월드 경계를 사용한다.
            foreach (var renderer in map.GetComponentsInChildren<MeshRenderer>())
            {
                var t = renderer.transform;
                if (!renderer.enabled || t.IsChildOf(map.Land) || IsEntityPlacement(t) ||
                    !renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null ||
                    IsGroundOverlay(filter.sharedMesh) || filter.sharedMesh.name.StartsWith("rpgpp_lt_sky_", StringComparison.OrdinalIgnoreCase))
                    continue;

                var lod = renderer.GetComponentInParent<LODGroup>();
                var levels = lod != null ? lod.GetLODs() : Array.Empty<LOD>();
                if (levels.Length > 0 && !levels[0].renderers.Contains(renderer)) continue;
                while (t != null && !solidTransforms.Contains(t)) t = t.parent;
                if (t == null) yield return renderer.bounds;
            }
        }

        public static void Snap(MapAuthoring map, MapPlacement placement, bool undo)
        {
            Vector3 p = placement.transform.position;
            float bottom = 0;
            if (placement.AlignRendererBottom)
            {
                var renderers = placement.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
                if (renderers.Length > 0) bottom = renderers.Min(r => r.bounds.min.y) - p.y;
            }
            p.y = Height(map, p) - bottom + placement.HeightOffset;
            if ((p - placement.transform.position).sqrMagnitude < .000001f) return;
            if (undo) Undo.RecordObject(placement.transform, "Land 높이 맞춤");
            placement.transform.position = p;
            EditorUtility.SetDirty(placement.transform);
        }

        public static void AssignPlacementIds(MapAuthoring map)
        {
            if (map.Placements == null) throw new InvalidOperationException("배치물 루트를 지정하세요.");
            foreach (var marker in map.gameObject.scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MapPlacement>(true)))
                if (!marker.transform.IsChildOf(map.transform) && marker.GetComponentInParent<MapAuthoring>() == null)
                    Undo.SetTransformParent(marker.transform, map.Placements, "배치물 연결");
            var placements = map.GetComponentsInChildren<MapPlacement>(true).Where(p => p.Kind != MapPlacementKind.Decoration).ToArray();
            var reserved = placements.Where(p => p.InstanceId > 0).Select(p => p.InstanceId).ToHashSet();
            var seen = new HashSet<int>();
            int next = 10000;
            foreach (var marker in placements)
            {
                if (marker.InstanceId > 0 && seen.Add(marker.InstanceId)) continue;
                while (reserved.Contains(next)) next++;
                Undo.RecordObject(marker, "스폰 ID 할당");
                marker.InstanceId = next++;
                reserved.Add(marker.InstanceId);
                seen.Add(marker.InstanceId);
                EditorUtility.SetDirty(marker);
                PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
            }
        }

        public static string Export(MapAuthoring map, string txtPath, string folderName, string contentPath,
            string prefabPath = null, string scenePath = null)
        {
            if (map == null || EditorApplication.isPlaying) throw new InvalidOperationException("편집 모드의 작업 맵을 선택하세요.");
            string full = Path.GetFullPath(txtPath);
            if (!full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("TXT 파일을 지정하세요.");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = map.VisualPrefabPath;
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = MapsFolder + "/" + folderName + "/Map" + map.MapId + "Visual.prefab";
            prefabPath = prefabPath.Replace('\\', '/');
            string assetsRoot = Path.GetFullPath("Assets") + Path.DirectorySeparatorChar;
            if (!prefabPath.StartsWith("Assets/", StringComparison.Ordinal) || !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFullPath(prefabPath).StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Assets 안의 클라이언트 프리팹 경로를 지정하세요.");
            if (scenePath != null && (!scenePath.StartsWith("Assets/", StringComparison.Ordinal) ||
                !Path.GetFullPath(scenePath).StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase) || !scenePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Assets 안의 작업 씬 경로를 지정하세요.");
            if (Path.GetFullPath(scenePath ?? "Temp/unused.unity") == Path.GetFullPath(prefabPath))
                throw new InvalidOperationException("씬과 프리팹은 서로 다른 파일이어야 합니다.");
            AssignPlacementIds(map);
            Physics.SyncTransforms();
            if (map.transform.position != Vector3.zero || Quaternion.Angle(map.transform.rotation, Quaternion.identity) > .001f || map.transform.lossyScale != Vector3.one)
                throw new InvalidOperationException("작업 맵 루트의 위치/회전/크기는 0/0/1을 유지하세요. 자식 오브젝트를 편집하세요.");
            if (map.MapId < 0 || map.Version < 1 || !Finite(map.Radius) || map.Radius <= 0)
                throw new InvalidOperationException("맵 ID, 버전, 반경을 확인하세요.");
            if (string.IsNullOrWhiteSpace(folderName) || folderName.Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '-'))
                throw new InvalidOperationException("폴더명은 글자·숫자·밑줄·하이픈으로 입력하세요.");
            if (!Finite(map.HeightStep) || map.HeightStep < .1f || !Finite(map.HeightSize.x) || !Finite(map.HeightSize.y) || map.HeightSize.x <= 0 || map.HeightSize.y <= 0)
                throw new InvalidOperationException("높이 영역과 간격을 확인하세요.");
            int cols = Mathf.CeilToInt(map.HeightSize.x / map.HeightStep) + 1;
            int rows = Mathf.CeilToInt(map.HeightSize.y / map.HeightStep) + 1;
            if (cols < 2 || rows < 2 || cols > 2048 || rows > 2048) throw new InvalidOperationException("높이 격자는 각 축 2~2048개여야 합니다.");
            if (!Finite(map.HeightOrigin.x) || !Finite(map.HeightOrigin.y) || !Finite(map.BoundaryCenter.x) || !Finite(map.BoundaryCenter.y)) throw new InvalidOperationException("좌표는 유한한 값이어야 합니다.");
            var placements = map.GetComponentsInChildren<MapPlacement>();
            var ids = new HashSet<int>();
            var monsters = Definitions(contentPath, MapPlacementKind.Monster);
            var resources = Definitions(contentPath, MapPlacementKind.Resource);
            foreach (var filter in map.GetComponentsInChildren<MeshFilter>())
            {
                if (!IsGroundOverlay(filter.sharedMesh) || IsEntityPlacement(filter.transform) ||
                    filter.GetComponents<MeshCollider>().Any(c => c.enabled && !c.isTrigger)) continue;
                Undo.AddComponent<MeshCollider>(filter.gameObject).sharedMesh = filter.sharedMesh;
            }
            Physics.SyncTransforms();
            foreach (var p in placements)
            {
                if (p.Kind != MapPlacementKind.Decoration && (p.InstanceId <= 0 || !ids.Add(p.InstanceId))) throw new InvalidOperationException("스폰 개체 ID가 0 이하이거나 중복됩니다.");
                if (p.Kind == MapPlacementKind.Monster && !monsters.Contains(p.DefinitionId) || p.Kind == MapPlacementKind.Resource && !resources.Contains(p.DefinitionId))
                    throw new InvalidOperationException($"없는 서버 정의 ID입니다: {p.name} / {p.DefinitionId}");
                Vector3 v = p.transform.position;
                if (!Finite(v.x) || !Finite(v.z) || Vector2.Distance(new Vector2(v.x,v.z),map.BoundaryCenter) > map.Radius)
                    throw new InvalidOperationException("배치물이 맵 경계 밖에 있습니다: " + p.name);
                Height(map, v);
            }
            Vector3 spawn = map.PlayerSpawn;
            if (!Finite(spawn.x) || !Finite(spawn.z) || Vector2.Distance(new Vector2(spawn.x,spawn.z),map.BoundaryCenter) > map.Radius) throw new InvalidOperationException("플레이어 스폰이 경계 밖입니다.");
            foreach (var p in placements)
                if (!p.GetComponentsInChildren<MeshCollider>().Any(c => IsGroundOverlay(c))) Snap(map, p, true);
            Physics.SyncTransforms();
            var ground = Ground(map);
            float rayY = BoundsOf(ground).max.y + 100;
            float[] heights = new float[cols * rows];
            for (int z = 0; z < rows; z++) for (int x = 0; x < cols; x++)
                heights[z * cols + x] = Height(ground, rayY, new Vector3(map.HeightOrigin.x + x * map.HeightStep, 0, map.HeightOrigin.y + z * map.HeightStep));
            spawn.y = Height(ground, rayY, spawn);
            string[] surface = File.Exists(full) ? File.ReadLines(full).Select(line => line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(row => row.Length == 8 && row[0] == "surface" && row[1] == map.MapId.ToString(CultureInfo.InvariantCulture)) : null;
            string heightName = surface != null ? surface[7] : "Map" + map.MapId + ".heights";
            string heightPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(full), heightName));
            if (!heightPath.EndsWith(".heights", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("서버 surface의 높이 파일 확장자는 .heights여야 합니다.");
            var text = new StringBuilder();
            int m = map.MapId;
            text.AppendLine($"map {m} {F(map.Radius)}");
            text.AppendLine($"version {m} {map.Version}");
            text.AppendLine($"spawn {m} {F(spawn.x)} {F(spawn.y)} {F(spawn.z)} {F(map.BoundaryCenter.x)} {F(map.BoundaryCenter.y)}");
            text.AppendLine($"surface {m} {F(map.HeightOrigin.x)} {F(map.HeightOrigin.y)} {F(map.HeightStep)} {cols} {rows} {heightName}");
            var extraRows = map.AdditionalServerRows ?? Array.Empty<string>();
            if (extraRows.Length == 0 && File.Exists(full))
                extraRows = File.ReadAllLines(full).Where(line =>
                {
                    var row = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    return row.Length > 1 && !row[0].StartsWith("#") &&
                        !new[] { "map", "version", "respawn", "spawn", "surface", "monsterspawn", "resourcespawn", "box" }.Contains(row[0]);
                }).ToArray();
            foreach (string line in extraRows)
                if (line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() != "respawn")
                    text.AppendLine(line);
            foreach (var p in placements.OrderBy(p => p.InstanceId))
            {
                Vector3 v = p.transform.position;
                string line = $"{m} {p.InstanceId} {p.DefinitionId} {F(v.x)} {F(v.z)}";
                if (p.Kind == MapPlacementKind.Monster) text.AppendLine("monsterspawn " + line);
                if (p.Kind == MapPlacementKind.Resource) text.AppendLine("resourcespawn " + line);
            }
            int boxId = 1000000;
            foreach (Bounds b in WallBounds(map).Distinct())
            {
                var closest = b.ClosestPoint(new Vector3(map.BoundaryCenter.x, b.center.y, map.BoundaryCenter.y));
                if (Vector2.Distance(new Vector2(closest.x, closest.z), map.BoundaryCenter) > map.Radius) continue;
                if (b.extents.x <= 0 || b.extents.z <= 0) continue;
                if (GroundPoint(ground, new Ray(new Vector3(b.center.x, rayY, b.center.z), Vector3.down), out var floor) &&
                    (b.max.y <= floor.y || b.min.y > floor.y + 2)) continue;
                while (ids.Contains(boxId)) boxId++;
                text.AppendLine($"box {m} {boxId++} {F(b.center.x)} {F(b.center.z)} {F(b.extents.x)} {F(b.extents.z)}");
            }
            string folder = Path.GetDirectoryName(prefabPath).Replace('\\', '/');
            var paths = new List<string> { full, heightPath, prefabPath, prefabPath + ".meta" };
            if (scenePath != null) { paths.Add(scenePath); paths.Add(scenePath + ".meta"); }
            var backups = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            string oldServerPath = map.ServerMapPath, oldVisualPath = map.VisualPrefabPath;
            Vector3 oldSpawn = map.PlayerSpawn;
            GameObject copy = null;
            string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string heightTemp = heightPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                Directory.CreateDirectory(Path.GetDirectoryName(heightPath));
                // The workspace owns editable geometry. Updating its output must not nest that output inside itself.
                foreach (var instance in map.GetComponentsInChildren<Transform>(true)
                    .Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == prefabPath)
                    .Select(t => t.gameObject).ToArray())
                    PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.UserAction);
                copy = UnityEngine.Object.Instantiate(map.gameObject);
                copy.name = "Map" + m + "Visual";
                var authoring = copy.GetComponent<MapAuthoring>();
                int groundLayer = LayerMask.NameToLayer("Ground");
                if (groundLayer >= 0) foreach (var c in copy.GetComponentsInChildren<Collider>(true))
                {
                    if (c.transform.IsChildOf(authoring.Land) || IsGroundOverlay(c) && !IsEntityPlacement(c.transform))
                        c.gameObject.layer = groundLayer;
                    else if (c.gameObject.layer == groundLayer)
                        c.gameObject.layer = 0;
                }
                foreach (var p in copy.GetComponentsInChildren<MapPlacement>(true))
                {
                    if (p.Kind == MapPlacementKind.Decoration) UnityEngine.Object.DestroyImmediate(p);
                    else UnityEngine.Object.DestroyImmediate(p.gameObject);
                }
                UnityEngine.Object.DestroyImmediate(copy.GetComponent<MapAuthoring>());
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
                if (PrefabUtility.SaveAsPrefabAsset(copy, prefabPath) == null) throw new IOException("프리팹 생성 실패");
                UnityEngine.Object.DestroyImmediate(copy);
                copy = null;
                using (var writer = new BinaryWriter(File.Create(heightTemp))) foreach (float h in heights) writer.Write(h);
                File.WriteAllText(temp, text.ToString(), new UTF8Encoding(false));
                Undo.RecordObject(map, "맵 저장 경로");
                map.ServerMapPath = FileUtil.GetProjectRelativePath(full);
                if (string.IsNullOrEmpty(map.ServerMapPath)) map.ServerMapPath = full;
                map.VisualPrefabPath = prefabPath;
                map.PlayerSpawn = spawn;
                EditorUtility.SetDirty(map);
                EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
                if (scenePath != null && !EditorSceneManager.SaveScene(map.gameObject.scene, scenePath))
                    throw new IOException("작업 씬을 저장하지 못했습니다.");
                if (File.Exists(heightPath)) File.Replace(heightTemp, heightPath, null); else File.Move(heightTemp, heightPath);
                if (File.Exists(full)) File.Replace(temp, full, null); else File.Move(temp, full);
                return prefabPath;
            }
            catch
            {
                foreach (var backup in backups)
                    if (backup.Value != null)
                    {
                        if (!File.Exists(backup.Key) || !File.ReadAllBytes(backup.Key).SequenceEqual(backup.Value))
                            File.WriteAllBytes(backup.Key, backup.Value);
                    }
                    else if (File.Exists(backup.Key)) File.Delete(backup.Key);
                map.ServerMapPath = oldServerPath;
                map.VisualPrefabPath = oldVisualPath;
                map.PlayerSpawn = oldSpawn;
                EditorUtility.SetDirty(map);
                EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
                throw;
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(heightTemp)) File.Delete(heightTemp);
                AssetDatabase.Refresh();
            }
        }
    }
}
