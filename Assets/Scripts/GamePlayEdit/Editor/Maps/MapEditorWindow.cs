using System;
using System.IO;
using System.Linq;
using EverWind.EntityEditing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EverWind.MapEditing
{
    public sealed class MapEditorWindow : EditorWindow
    {
        [SerializeField] MapAuthoring map;
        [SerializeField] SceneAsset workspace;
        Vector2 scroll;
        string feedback;
        MessageType feedbackType;
        public const string DefaultMapPath = MapEditorExport.MapsFolder + "/Common/DefaultMap.prefab";

        [MenuItem("Tools/EverWind/Map Editor")]
        public static void Open() => GetWindow<MapEditorWindow>("EverWind 맵 편집기");

        void OnEnable()
        {
            minSize = new Vector2(350, 540);
            SceneView.duringSceneGui += OnSceneGUI;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            Undo.undoRedoPerformed += Repaint;
            BindScene(SceneManager.GetActiveScene());
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            Undo.undoRedoPerformed -= Repaint;
        }

        void OnSceneOpened(Scene scene, OpenSceneMode mode) => BindScene(scene);

        void BindScene(Scene scene)
        {
            map = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MapAuthoring>(true)).SingleOrDefault();
            workspace = AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path);
            feedback = null;
            Repaint();
        }

        void Run(Action action)
        {
            try { action(); }
            catch (ExitGUIException) { throw; }
            catch (Exception e) { feedback = e.Message; feedbackType = MessageType.Error; }
            Repaint();
        }

        void RunSceneAction(Action action)
        {
            EditorApplication.delayCall += () => { if (this != null) Run(action); };
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("맵 편집", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                var selectedScene = (SceneAsset)EditorGUILayout.ObjectField("작업 맵", workspace, typeof(SceneAsset), false);
                if (selectedScene != workspace && selectedScene != null)
                    RunSceneAction(() => OpenWorkspace(AssetDatabase.GetAssetPath(selectedScene)));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("작업 씬 열기")) RunSceneAction(ChooseWorkspace);
                    if (GUILayout.Button("새 작업 씬")) RunSceneAction(CreateMap);
                    if (GUILayout.Button("Scene 보기")) Run(FocusMap);
                }
                if (map == null)
                {
                    EditorGUILayout.HelpBox("MapAuthoring이 있는 작업 씬을 선택하세요.", MessageType.Info);
                    if (!string.IsNullOrEmpty(feedback)) EditorGUILayout.HelpBox(feedback, feedbackType);
                    return;
                }
                EditorGUILayout.HelpBox("몬스터·채집물의 배치용 프리팹을 Scene의 Land 위로 드래그하세요. 저장 및 업데이트를 누르면 작업 씬과 맵 파일을 저장하고 Addressables를 빌드합니다.", MessageType.Info);
                scroll = EditorGUILayout.BeginScrollView(scroll);
                var serialized = new SerializedObject(map);
                serialized.Update();
                foreach (string name in new[] { "MapId", "Version", "Land", "Geometry", "Placements", "PlayerSpawn", "SnapOnMove" })
                    EditorGUILayout.PropertyField(serialized.FindProperty(name), new GUIContent(Label(name)));
                serialized.ApplyModifiedProperties();
                if (GUILayout.Button("모든 배치물 Land 높이 맞춤")) Run(() =>
                {
                    Physics.SyncTransforms();
                    foreach (var p in map.GetComponentsInChildren<MapPlacement>()) MapEditorExport.Snap(map, p, true);
                    EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
                });
                if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<MapPlacement>() is MapPlacement selected && selected.transform.IsChildOf(map.transform))
                {
                    EditorGUILayout.LabelField("선택 배치물 · " + selected.name, EditorStyles.boldLabel);
                    var marker = new SerializedObject(selected);
                    marker.Update();
                    foreach (string name in new[] { "Kind", "DefinitionId", "InstanceId", "AlignRendererBottom", "HeightOffset" })
                        using (new EditorGUI.DisabledScope(name == "Kind"))
                            EditorGUILayout.PropertyField(marker.FindProperty(name), new GUIContent(Label(name)));
                    marker.ApplyModifiedProperties();
                }
                EditorGUILayout.Space();
                if (!string.IsNullOrEmpty(map.ServerMapPath)) EditorGUILayout.LabelField("서버 맵", map.ServerMapPath, EditorStyles.wordWrappedLabel);
                if (!string.IsNullOrEmpty(map.VisualPrefabPath)) EditorGUILayout.LabelField("클라이언트 맵", map.VisualPrefabPath, EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("저장 및 업데이트")) RunSceneAction(SaveWorkspace);
                if (!string.IsNullOrEmpty(feedback)) EditorGUILayout.HelpBox(feedback, feedbackType);
                EditorGUILayout.EndScrollView();
            }
        }

        static string Label(string name)
        {
            switch (name)
            {
                case "MapId": return "맵 ID"; case "Version": return "맵 버전";
                case "Land": return "Land (지면 Collider 루트)"; case "Geometry": return "고정 지형·건물 루트";
                case "Placements": return "배치물 루트"; case "PlayerSpawn": return "플레이어 스폰";
                case "SnapOnMove": return "이동 후 자동 높이 맞춤"; case "Kind": return "용도";
                case "DefinitionId": return "서버 정의 ID"; case "InstanceId": return "스폰 개체 ID";
                case "AlignRendererBottom": return "모델 바닥 기준 정렬"; case "HeightOffset": return "추가 높이 보정";
                default: return name;
            }
        }

        void ChooseWorkspace()
        {
            string file = EditorUtility.OpenFilePanel("작업 씬 열기", MapEditorExport.MapsFolder + "/Workspaces", "unity");
            if (!string.IsNullOrEmpty(file)) OpenWorkspace(FileUtil.GetProjectRelativePath(file));
        }

        public void OpenWorkspace(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                throw new InvalidOperationException("프로젝트 안의 작업 씬을 선택하세요.");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BindScene(EditorSceneManager.OpenScene(path));
            if (map == null) throw new InvalidOperationException("선택한 씬에 MapAuthoring 작업 맵이 없습니다.");
            feedback = "Map" + map.MapId + " 작업 씬 열림";
            feedbackType = MessageType.Info;
            FocusMap();
        }

        public void CreateMap()
        {
            var defaultMap = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultMapPath);
            if (defaultMap == null) throw new FileNotFoundException("기본 월드가 없습니다.", DefaultMapPath);
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Map_Workspace");
            SceneManager.MoveGameObjectToScene(root, scene);
            map = root.AddComponent<MapAuthoring>();
            workspace = null;
            var geometry = new GameObject("Geometry");
            geometry.transform.SetParent(root.transform, false);
            map.Geometry = geometry.transform;
            var placements = new GameObject("Placements");
            placements.transform.SetParent(root.transform, false);
            map.Placements = placements.transform;
            var world = (GameObject)PrefabUtility.InstantiatePrefab(defaultMap, scene);
            world.transform.SetParent(map.Geometry, false);
            map.Land = world.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Terrain");
            if (map.Land == null) throw new InvalidOperationException("DefaultMap에 Terrain 루트가 필요합니다.");
            Physics.SyncTransforms();
            var center = DefaultMapSettings.Center;
            map.PlayerSpawn = new Vector3(center.x, MapEditorExport.Height(map, new Vector3(center.x, 0, center.y)), center.y);
            Undo.RegisterCreatedObjectUndo(root, "새 맵");
            feedback = "새 작업 맵 생성";
            feedbackType = MessageType.Info;
            FocusMap();
        }

        void FocusMap()
        {
            if (map == null) return;
            var view = GetWindow<SceneView>();
            view.Show();
            Selection.activeGameObject = map.gameObject;
            view.Frame(new Bounds(map.PlayerSpawn, new Vector3(map.Radius * 2, 10, map.Radius * 2)), true);
        }

        public GameObject Place(GameObject asset, Vector3 point)
        {
            if (asset == null || !PrefabUtility.IsPartOfPrefabAsset(asset)) throw new InvalidOperationException("프리팹 에셋을 지정하세요.");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, map.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, "프리팹 배치");
            go.transform.SetParent(map.Placements, true);
            go.transform.position = point;
            var marker = go.GetComponent<MapPlacement>() ?? Undo.AddComponent<MapPlacement>(go);
            marker.InstanceId = 0;
            MapEditorExport.AssignPlacementIds(map);
            Physics.SyncTransforms();
            MapEditorExport.Snap(map, marker, false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
            PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
            return go;
        }

        void OnSceneGUI(SceneView view)
        {
            if (map == null || map.Land == null || EditorApplication.isPlaying) return;
            var e = Event.current;
            if (map.SnapOnMove && e.type == EventType.MouseUp && e.button == 0)
                foreach (var p in Selection.transforms.Select(t => t.GetComponentInParent<MapPlacement>()).Where(p => p != null && p.transform.IsChildOf(map.transform)).Distinct())
                    Run(() => MapEditorExport.Snap(map, p, true));
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
            var assets = DragAndDrop.objectReferences.OfType<GameObject>().Where(PrefabUtility.IsPartOfPrefabAsset).ToArray();
            if (assets.Length == 0) return;
            try
            {
                if (!MapEditorExport.GroundPoint(map, HandleUtility.GUIPointToWorldRay(e.mousePosition), out var point))
                    DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                else
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    Handles.color = Color.cyan;
                    Handles.DrawWireDisc(point, Vector3.up, .5f);
                    if (e.type == EventType.DragPerform)
                    {
                        DragAndDrop.AcceptDrag();
                        foreach (var asset in assets) Place(asset, point);
                    }
                }
            }
            catch (Exception error) { feedback = error.Message; feedbackType = MessageType.Error; DragAndDrop.visualMode = DragAndDropVisualMode.Rejected; }
            e.Use();
            view.Repaint();
        }

        public void SaveWorkspace()
        {
            if (map == null) throw new InvalidOperationException("작업 씬을 선택하세요.");
            string scenePath = map.gameObject.scene.path;
            if (string.IsNullOrEmpty(scenePath))
                scenePath = EditorUtility.SaveFilePanelInProject("작업 씬 저장 위치", "Map" + map.MapId + "_Workspace", "unity", "작업 씬을 저장하세요.", MapEditorExport.MapsFolder + "/Workspaces");
            if (string.IsNullOrEmpty(scenePath)) return;
            string serverPath = map.ServerMapPath;
            string existingServer = "EverWindServer/LoginServer/Content/MapData/Maps/Map" + map.MapId + ".txt";
            if (string.IsNullOrEmpty(serverPath) && File.Exists(existingServer)) serverPath = existingServer;
            if (string.IsNullOrEmpty(serverPath))
                serverPath = EditorUtility.SaveFilePanel("서버 맵 TXT 저장 위치", Path.GetFullPath("EverWindServer/LoginServer/Content/MapData/Maps"), "Map" + map.MapId, "txt");
            if (string.IsNullOrEmpty(serverPath)) return;
            string visualPath = map.VisualPrefabPath;
            if (string.IsNullOrEmpty(visualPath))
            {
                var candidates = AssetDatabase.FindAssets("Map" + map.MapId + "Visual t:Prefab", new[] { MapEditorExport.MapsFolder })
                    .Select(AssetDatabase.GUIDToAssetPath).Where(p => Path.GetFileName(p) == "Map" + map.MapId + "Visual.prefab").ToArray();
                if (candidates.Length == 1) visualPath = candidates[0];
            }
            if (string.IsNullOrEmpty(visualPath))
                visualPath = EditorUtility.SaveFilePanelInProject("클라이언트 맵 프리팹 저장 위치", "Map" + map.MapId + "Visual", "prefab", "기존 출력 프리팹이 있으면 해당 파일을 선택하세요.", MapEditorExport.MapsFolder);
            if (string.IsNullOrEmpty(visualPath)) return;
            MapEditorExport.Export(map, serverPath, "Map" + map.MapId, MapEditorExport.ContentPath, visualPath, scenePath);
            workspace = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            try
            {
                EntityEditorGenerate.BuildContent();
                feedback = "작업 씬·클라이언트 프리팹·서버 맵 저장 및 Addressables 빌드 완료";
                feedbackType = MessageType.Info;
            }
            catch (Exception e)
            {
                feedback = "맵은 저장됐지만 Addressables 빌드에 실패했습니다. Tools > EverWind > Rebuild Addressables에서 다시 빌드할 수 있습니다.\n" + e.Message;
                feedbackType = MessageType.Error;
            }
        }
    }
}
