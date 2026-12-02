using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EverWind.Gameplay;
using EverWind.MapEditing;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace EverWind.EntityEditing
{
    public static class EntityEditorGenerate
    {
        static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);
        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        static string PathOf(UnityEngine.AddressableAssets.AssetReference reference) => reference != null ? AssetDatabase.GUIDToAssetPath(reference.AssetGUID) : "";

        public static EntityEditorData Load(EntityEditorKind kind, int id, SceneAsset registration)
        {
            if (registration == null) throw new InvalidOperationException("등록 씬을 지정하세요.");
            var content = EntityContentFile.Read();
            var d = new EntityEditorData { Kind = kind, DefinitionId = id, RegistrationScene = registration, ReplaceResourceVisual = true };
            string[] row = content.Row(kind == EntityEditorKind.Player ? "player" : kind == EntityEditorKind.Monster ? "monster" : "resource", kind == EntityEditorKind.Player ? 0 : id);
            if (kind == EntityEditorKind.Monster)
            {
                d.VisualId = I(row[2]); d.Attack = I(row[3]); d.Defence = I(row[4]); d.MoveSpeed = F(row[5]); d.MaxHp = I(row[6]);
                d.Radius = F(row[7]); d.Experience = I(row[8]); d.AttackSkillId = I(row[9]); d.AttackCooldown = F(row[10]);
                if (row.Length > 11) d.RespawnSeconds = F(row[11]);
            }
            else if (kind == EntityEditorKind.Resource)
            { d.ItemId = I(row[2]); d.Capacity = I(row[3]); d.Radius = F(row[4]); d.GatherTime = F(row[5]); d.RefillDelay = F(row[6]); }
            else { d.Attack = I(row[1]); d.Defence = I(row[2]); }
            var scene = EditorSceneManager.OpenPreviewScene(AssetDatabase.GetAssetPath(registration));
            try
            {
                var container = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ContainerInMap>(true)).Single();
                if (kind == EntityEditorKind.Player)
                { d.SourceVisualPath = PathOf(container.PlayerVisual); d.SourceProfilePath = PathOf(container.PlayerProfile); }
                else if (kind == EntityEditorKind.Monster)
                {
                    if (d.VisualId >= (container.MonsterVisuals?.Length ?? 0) || d.VisualId >= (container.MonsterProfiles?.Length ?? 0)) throw new InvalidOperationException("몬스터 외형 등록이 없습니다.");
                    d.SourceVisualPath = PathOf(container.MonsterVisuals[d.VisualId]); d.SourceProfilePath = PathOf(container.MonsterProfiles[d.VisualId]);
                }
                else
                {
                    var catalog = AssetDatabase.LoadAssetAtPath<GameplayCatalog>(PathOf(container.CommonCatalog));
                    var entry = catalog.Visuals.SingleOrDefault(v => v != null && v.Item == d.ItemId);
                    if (entry == null) throw new InvalidOperationException("채집물 외형 등록이 없습니다.");
                    d.SourceVisualPath = !string.IsNullOrEmpty(PathOf(entry.ResourceReference)) ? PathOf(entry.ResourceReference) : AssetDatabase.GetAssetPath(entry.Resource);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            d.Model = AssetDatabase.LoadAssetAtPath<GameObject>(d.SourceVisualPath);
            if (d.Model == null || !d.SourceVisualPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("수정 가능한 등록 Visual 프리팹이 없습니다.");
            d.Name = Path.GetFileNameWithoutExtension(d.SourceVisualPath);
            var profile = AssetDatabase.LoadAssetAtPath<ActionVisualProfile>(d.SourceProfilePath);
            if (d.Alive)
            {
                if (profile == null) throw new InvalidOperationException("등록된 ActionVisualProfile을 찾을 수 없습니다.");
                CopyProfile(d, profile);
                string controller = AssetDatabase.GetAssetPath(profile.Controller);
                d.SourceControllerPath = profile.Controller is AnimatorOverrideController ? controller : d.Folder + "/" + d.Name + ".Entity.overrideController";
                d.Avatar = d.Model.GetComponentInChildren<Animator>(true)?.avatar;
            }
            if (kind != EntityEditorKind.Player)
            {
                var marker = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Scripts/GamePlayEdit" })
                    .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p.Contains("/Entities/") ? 0 : 1).ThenBy(p => p)
                    .Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<MapPlacement>())
                    .FirstOrDefault(p => p != null && p.DefinitionId == id && p.Kind == (kind == EntityEditorKind.Monster ? MapPlacementKind.Monster : MapPlacementKind.Resource));
                if (marker != null)
                {
                    d.SourcePlacementPath = AssetDatabase.GetAssetPath(marker);
                    d.PlacementInstanceId = marker.InstanceId;
                    d.AlignRendererBottom = marker.AlignRendererBottom; d.HeightOffset = marker.HeightOffset;
                }
                if (!d.Alive && d.Model.transform.childCount == 1 && d.Model.GetComponent<Renderer>() == null)
                {
                    var child = d.Model.transform.GetChild(0);
                    d.VisualOffset = child.localPosition; d.VisualEuler = child.localEulerAngles;
                    d.SourceModelScale = child.localScale;
                    // Keep the existing child scale when no replacement model is selected.
                }
                else if (!d.Alive) d.SourceModelScale = d.Model.transform.localScale;
            }
            d.SourceName = d.Name; d.SourceKind = d.Kind; d.SourceDefinitionId = d.DefinitionId; d.SourceVisualId = d.VisualId; d.SourceItemId = d.ItemId;
            d.SourceContent = File.ReadAllText(MapEditorExport.ContentPath);
            if (d.Kind == EntityEditorKind.Player) d.SourceWeaponPaths = Enumerable.Range(0, d.Weapons.Count).Select(i => WeaponPath(d, i)).ToArray();
            d.SourceAssetHashes = Fingerprints(d);
            return d;
        }

        public static string[] Fingerprints(EntityEditorData d)
        {
            var paths = new List<string> { d.VisualPath, d.Alive ? d.ProfilePath : null, d.Alive ? d.ControllerPath : null, d.PlacementPath };
            if (d.Kind == EntityEditorKind.Player) paths.AddRange(d.Editing ? d.SourceWeaponPaths : Enumerable.Range(0, d.Weapons.Count).Select(i => WeaponPath(d, i)));
            if (d.Kind == EntityEditorKind.Player)
            {
                var scene = EditorSceneManager.OpenPreviewScene(AssetDatabase.GetAssetPath(d.RegistrationScene));
                try { paths.AddRange(PlayerRootPaths(Container(scene))); }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return paths
                    .Where(p => !string.IsNullOrEmpty(p)).Select(p => p + ":" + (File.Exists(p) ? Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(p))) : "missing")).ToArray();
        }

        public static void CopyProfile(EntityEditorData d, ActionVisualProfile p)
        {
            d.Idle = p.ResolveClip("Idle"); d.Run = p.ResolveClip("Run"); d.CombatIdle = p.ResolveClip("CombatIdle"); d.CombatRun = p.ResolveClip("CombatRun");
            d.Gather = p.ResolveClip("Gather"); d.Craft = p.ResolveClip("Craft"); d.Hit = p.ResolveClip("Hit"); d.Knockback = p.ResolveClip("Knockback"); d.Dead = p.ResolveClip("Dead"); d.Success = p.ResolveClip("Success");
            d.Skills = Enumerable.Range(1, 5).Select(i => p.ResolveClip(SkillDefinition.AnimationState(i))).ToArray();
            d.VisualOffset = p.VisualOffset; d.VisualEuler = p.VisualEuler; d.VisualScale = p.VisualScale; d.DeadHeightOffset = p.DeadHeightOffset;
            d.SwingEffect = p.SwingEffect; d.HitEffect = p.HitEffect; d.EffectOffset = p.EffectOffset; d.SwingCue = p.SwingCue; d.AttackImpactNormalized = p.AttackImpactNormalized;
            d.SwingEffectOffset = p.SwingEffectOffset; d.SwingEffectRotation = p.SwingEffectRotation; d.SwingEffectScale = p.SwingEffectScale;
            d.HitEffectOffset = p.HitEffectOffset; d.HitEffectRotation = p.HitEffectRotation; d.HitEffectScale = p.HitEffectScale;
            d.RunEffect = p.RunEffect; d.RunEffectOffset = p.RunEffectOffset; d.RunEffectScale = p.RunEffectScale;
            d.ExperienceEffect = p.ExperienceEffect;
            if (p is PlayerVisualProfile player && d.Kind == EntityEditorKind.Player)
            {
                d.Weapons = player.Weapons.Select(w => EntityEditorData.WeaponData.Load(w.Model, w.Animation)).ToList();
                d.WeaponIndex = Mathf.Clamp(player.DefaultWeapon, 0, Mathf.Max(0, d.Weapons.Count - 1));
            }
            LoadSkillFallbacks(d);
        }

        public static void LoadSkillFallbacks(EntityEditorData data)
        {
            if (data.Kind != EntityEditorKind.Player || data.RegistrationScene == null) return;
            var scene = EditorSceneManager.OpenPreviewScene(AssetDatabase.GetAssetPath(data.RegistrationScene));
            try
            {
                var catalog = Catalog(Container(scene));
                data.SkillFallbacks = Enumerable.Range(1, 5).Select(slot =>
                    catalog.Skills.Select(s => s.Definition).FirstOrDefault(s => s != null && s.AnimationSlot == slot)?.Animation).ToArray();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        public const string SharedControllerPath = "Assets/Scripts/GamePlayEdit/Animation/Shared/Alive.controller";
        public const string DefaultScenePath = "Assets/Scenes/LogIn.unity";
        public static readonly string[] States = { "Idle", "Run", "CombatIdle", "CombatRun", "Skill1", "Skill2", "Skill3", "Skill4", "Ulti", "Gather", "Craft", "Hit", "Knockback", "Dead", "Success" };

        public static void Validate(EntityEditorData data)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
                throw new InvalidOperationException("컴파일·플레이·빌드 중에는 생성할 수 없습니다.");
            if (data == null || !Enum.IsDefined(typeof(EntityEditorKind), data.Kind)) throw new InvalidOperationException("엔티티 종류를 선택하세요.");
            if (!data.Editing && (string.IsNullOrWhiteSpace(data.Name) || data.Name.Length > 64 || data.Name.Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '-')))
                throw new InvalidOperationException("이름은 64자 이내의 글자·숫자·밑줄·하이픈으로 입력하세요.");
            if (!data.Editing && System.Text.RegularExpressions.Regex.IsMatch(data.Name, "^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidOperationException("운영체제 예약 이름은 사용할 수 없습니다.");
            if (!data.Editing && (Directory.Exists(data.Folder) || File.Exists(data.Folder) || File.Exists(data.Folder + ".meta")))
                throw new InvalidOperationException("같은 이름의 생성 폴더가 있습니다. 새 이름을 입력하세요. 기존 결과는 덮어쓰지 않습니다.");
            if (data.Editing)
            {
                if (data.Name != data.SourceName || data.Kind != data.SourceKind || data.DefinitionId != data.SourceDefinitionId || data.VisualId != data.SourceVisualId || data.ItemId != data.SourceItemId)
                    throw new InvalidOperationException("기존 엔티티 이름·종류·ID는 변경할 수 없습니다.");
                if (data.SourceContent != File.ReadAllText(MapEditorExport.ContentPath)) throw new InvalidOperationException("서버 데이터가 변경되었습니다. 기존 엔티티를 다시 불러오세요.");
                if (data.SourceAssetHashes == null || !data.SourceAssetHashes.SequenceEqual(EntityEditorGenerate.Fingerprints(data))) throw new InvalidOperationException("원본 에셋이 변경되었습니다. 기존 엔티티를 다시 불러오세요.");
                foreach (string path in new[] { data.VisualPath, data.ProfilePath, data.ControllerPath, data.PlacementPath }.Where(p => !string.IsNullOrEmpty(p)))
                    if (EditorUtility.IsDirty(AssetDatabase.LoadMainAssetAtPath(path))) throw new InvalidOperationException("원본 에셋의 미저장 변경을 먼저 저장하세요: " + path);
            }
            if (data.Model == null || !EditorUtility.IsPersistent(data.Model) || !AssetDatabase.IsMainAsset(data.Model))
                throw new InvalidOperationException("Project의 모델 또는 프리팹 루트 에셋을 지정하세요.");
            if (data.Model.GetComponentsInChildren<Renderer>(true).Length == 0) throw new InvalidOperationException("모델에 Renderer가 없습니다.");
            if (data.Model.GetComponentsInChildren<MonoBehaviour>(true).Any(c => c == null || !(data.Kind == EntityEditorKind.Player && c is WeaponLocate)))
                throw new InvalidOperationException("게임플레이 스크립트나 누락된 스크립트가 없는 외형 전용 모델/프리팹을 지정하세요.");
            Vector(data.VisualOffset, "외형 위치"); Vector(data.VisualEuler, "외형 회전"); Vector(data.EffectOffset, "이펙트 위치");
            EntityContentFile.Positive(data.VisualScale, "외형 크기");
            if (!EntityContentFile.Finite(data.HeightOffset) || !EntityContentFile.Finite(data.DeadHeightOffset)) throw new InvalidOperationException("높이 보정은 유한한 값이어야 합니다.");
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null || settings.DefaultGroup == null || settings.ActivePlayerDataBuilder == null)
                throw new InvalidOperationException("Addressables 설정·기본 그룹·콘텐츠 빌더를 먼저 지정하세요.");
            if (EditorUtility.IsDirty(settings.DefaultGroup))
                throw new InvalidOperationException("Addressables 기본 그룹의 미저장 변경을 먼저 저장하세요.");
            for (int i = 0; i < SceneManager.sceneCount; ++i)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("열린 씬의 미저장 변경을 먼저 저장하세요. 자동으로 저장하지 않습니다.");
            EntityContentFile.Read().Validate(data);
            if (data.Alive)
            {
                var shared = AssetDatabase.LoadAssetAtPath<AnimatorController>(SharedControllerPath);
                if (shared == null || States.Any(s => !shared.animationClips.Any(c => c.name == s)))
                    throw new InvalidOperationException("기존 공통 Alive Animator의 필수 상태 클립이 없습니다.");
                var animators = data.Model.GetComponentsInChildren<Animator>(true);
                if (animators.Length > 1 || data.Model.GetComponentInChildren<Animation>(true) != null)
                    throw new InvalidOperationException("Animator는 최대 하나만 사용하고 Legacy Animation은 제거하세요.");
                if (data.Idle == null || data.Run == null || data.Hit == null || data.Dead == null || data.Skills == null || data.Skills.Length != 5 || data.Skills[0] == null)
                    throw new InvalidOperationException("대기·이동·기본 공격(Skill1)·피격·사망 클립을 지정하세요.");
                if (data.Kind == EntityEditorKind.Player && data.Gather == null) throw new InvalidOperationException("플레이어는 채집 클립도 필요합니다.");
                Avatar avatar = data.Avatar != null ? data.Avatar : animators.FirstOrDefault()?.avatar;
                if (avatar != null && (!EditorUtility.IsPersistent(avatar) || !avatar.isValid)) throw new InvalidOperationException("유효한 Avatar 에셋을 지정하세요.");
                foreach (string state in States)
                {
                    var clip = data.Clip(state);
                    if (clip == null || !EditorUtility.IsPersistent(clip) || clip.legacy || clip.length <= 0)
                        throw new InvalidOperationException("유효한 Mecanim 클립이 필요합니다: " + state);
                    if (clip.humanMotion && (avatar == null || !avatar.isHuman))
                        throw new InvalidOperationException("Humanoid 클립에는 모델에 맞는 Humanoid Avatar가 필요합니다: " + state);
                }
                if (data.Kind == EntityEditorKind.Player)
                {
                    if (data.Weapons.Count > 0 && (data.WeaponIndex < 0 || data.WeaponIndex >= data.Weapons.Count))
                        throw new InvalidOperationException("기본 무기를 선택하세요.");
                    if (data.Weapons.Any(w => w.Model == null || !PrefabUtility.IsPartOfPrefabAsset(w.Model) || w.Model.transform.parent != null ||
                        w.Skills == null || w.Skills.Length != 5) ||
                        data.Weapons.Select(w => w.Model).Distinct().Count() != data.Weapons.Count)
                        throw new InvalidOperationException("무기 목록에는 서로 다른 WeaponLocate 프리팹을 지정하세요.");
                    foreach (var group in data.Weapons.Where(w => w.Source != null).GroupBy(w => w.Source))
                        if (group.Any(w => w.CombatIdle != group.First().CombatIdle || w.CombatRun != group.First().CombatRun || !w.Skills.SequenceEqual(group.First().Skills)))
                            throw new InvalidOperationException("같은 WeaponAnimation을 공유하는 무기에는 동일한 클립을 설정하세요.");
                    foreach (var weapon in data.Weapons)
                        foreach (var clip in weapon.Skills.Concat(new[] { weapon.CombatIdle, weapon.CombatRun }).Where(c => c != null))
                            if (!EditorUtility.IsPersistent(clip) || clip.legacy || clip.length <= 0 || (clip.humanMotion && (avatar == null || !avatar.isHuman)))
                                throw new InvalidOperationException("모델 Avatar와 호환되는 무기 애니메이션 클립을 지정하세요.");
                }
                if (data.Kind == EntityEditorKind.Monster)
                {
                    ValidateEffect(data.SwingEffect);
                    ValidateEffect(data.ExperienceEffect);
                    if (data.ExperienceEffect != null && (data.ExperienceEffect.GetComponent<ExperienceParticles>() == null || data.ExperienceEffect.GetComponentInChildren<ParticleSystemForceField>(true) == null))
                        throw new InvalidOperationException("경험치 파티클에는 루트의 ExperienceParticles와 자식 Force Field가 필요합니다.");
                    Vector(data.SwingEffectOffset, "공격 파티클 위치"); Vector(data.SwingEffectRotation, "공격 파티클 회전");
                    Scale(data.SwingEffectScale);
                    EntityContentFile.NonNegative(data.SwingCue, "공격 이펙트 지연");
                    if (data.SwingEffect != null && data.SwingCue >= data.Skills[0].length)
                        throw new InvalidOperationException("공격 이펙트 지연은 기본 공격 클립 길이보다 작아야 합니다. 클립이 끝난 뒤에는 재생할 수 없습니다.");
                }
                ValidateEffect(data.HitEffect);
                ValidateEffect(data.RunEffect);
                if (data.RunEffect != null && data.RunEffect.GetComponentInChildren<ParticleSystem>(true) == null)
                    throw new InvalidOperationException("달리기 효과에는 ParticleSystem이 필요합니다.");
                Vector(data.RunEffectOffset, "달리기 파티클 위치"); Scale(data.RunEffectScale);
                Vector(data.HitEffectOffset, "피격 파티클 위치"); Vector(data.HitEffectRotation, "피격 파티클 회전");
                Scale(data.HitEffectScale);
                if (!EntityContentFile.Finite(data.AttackImpactNormalized) || data.AttackImpactNormalized < .05f || data.AttackImpactNormalized > .95f)
                    throw new InvalidOperationException("타격 표현 비율은 0.05~0.95여야 합니다.");
            }
            string scenePath = AssetDatabase.GetAssetPath(data.RegistrationScene);
            if (string.IsNullOrEmpty(scenePath)) throw new InvalidOperationException("ContainerInMap이 있는 등록 씬을 지정하세요.");
            var scene = EditorSceneManager.OpenPreviewScene(scenePath);
            try { ValidateRegistration(data, Container(scene)); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static void Scale(Vector3 value)
        {
            Vector(value, "파티클 스케일");
            if (value.x <= 0 || value.y <= 0 || value.z <= 0) throw new InvalidOperationException("파티클 스케일 XYZ는 모두 0보다 커야 합니다.");
        }

        static void ValidateEffect(GameObject effect)
        {
            if (effect != null && (!EditorUtility.IsPersistent(effect) || !AssetDatabase.IsMainAsset(effect)))
                throw new InvalidOperationException("이펙트는 Project의 프리팹 에셋을 지정하세요.");
        }

        static void Vector(Vector3 v, string label)
        {
            if (!EntityContentFile.Finite(v.x) || !EntityContentFile.Finite(v.y) || !EntityContentFile.Finite(v.z))
                throw new InvalidOperationException(label + "에 NaN/Infinity를 사용할 수 없습니다.");
        }

        static ContainerInMap Container(Scene scene)
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ContainerInMap>(true)).ToArray();
            if (all.Length != 1) throw new InvalidOperationException("등록 씬에는 ContainerInMap이 정확히 하나 있어야 합니다.");
            return all[0];
        }

        static GameplayCatalog Catalog(ContainerInMap container)
        {
            if (container.CommonCatalog == null || !container.CommonCatalog.RuntimeKeyIsValid()) throw new InvalidOperationException("ContainerInMap의 CommonCatalog 참조가 없습니다.");
            var catalog = AssetDatabase.LoadAssetAtPath<GameplayCatalog>(AssetDatabase.GUIDToAssetPath(container.CommonCatalog.AssetGUID));
            if (catalog == null) throw new InvalidOperationException("ContainerInMap의 CommonCatalog 참조가 없습니다.");
            return catalog;
        }

        public static ActionVisualProfile LoadPlayerProfile(SceneAsset registration = null)
        {
            string path = registration != null ? AssetDatabase.GetAssetPath(registration) : DefaultScenePath;
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try { return AssetDatabase.LoadAssetAtPath<ActionVisualProfile>(PathOf(Container(scene).PlayerProfile)); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        public static GameObject LoadPlayerVisual(out ActionVisualProfile profile, SceneAsset registration = null)
        {
            string path = registration != null ? AssetDatabase.GetAssetPath(registration) : DefaultScenePath;
            var scene = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                var container = Container(scene);
                profile = AssetDatabase.LoadAssetAtPath<ActionVisualProfile>(PathOf(container.PlayerProfile));
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(PathOf(container.LocalPlayerRoot));
                return root != null ? root.transform.Find("Visual")?.gameObject : null;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static string[] PlayerRootPaths(ContainerInMap container)
        {
            var paths = new[] { PathOf(container.LocalPlayerRoot), PathOf(container.OtherPlayerRoot) };
            if (paths.Any(string.IsNullOrEmpty) || paths[0] == paths[1])
                throw new InvalidOperationException("서로 다른 내 플레이어·다른 플레이어 실행 루트 프리팹을 등록하세요.");
            foreach (string path in paths)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null || root.activeSelf || root.transform.Find("Visual") == null || root.GetComponent<ServerTransmitter>() != null)
                    throw new InvalidOperationException("Visual 자식이 있는 비활성 플레이어 실행 루트가 필요합니다: " + path);
                if (EditorUtility.IsDirty(root)) throw new InvalidOperationException("실행 루트의 미저장 변경을 먼저 저장하세요: " + path);
            }
            var local = AssetDatabase.LoadAssetAtPath<GameObject>(paths[0]);
            var remote = AssetDatabase.LoadAssetAtPath<GameObject>(paths[1]);
            var controller = local.GetComponent<PlayerActionController>();
            if (controller == null || controller.Motor != local.GetComponent<MovementMotor>() || controller.Motor == null ||
                remote.GetComponent<PlayerActionController>() != null || remote.GetComponent<MovementMotor>() != null)
                throw new InvalidOperationException("내 플레이어·다른 플레이어 실행 루트의 이동/입력 구성을 확인하세요.");
            return paths;
        }

        sealed class PlayerAppearance
        {
            public Mesh SourceMesh, Mesh;
            public Material[] SourceMaterials, Materials;
        }

        static Mesh RendererMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skin) return skin.sharedMesh;
            var filter = renderer.GetComponent<MeshFilter>();
            return filter != null ? filter.sharedMesh : null;
        }

        static PlayerAppearance[] PlayerAppearances(string path)
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.Find("Visual").GetComponentsInChildren<Renderer>(true)
                .Select(r => new { Renderer = r, Source = PrefabUtility.GetCorrespondingObjectFromSource(r) })
                .Where(r => r.Source != null && (RendererMesh(r.Renderer) != RendererMesh(r.Source) || !r.Renderer.sharedMaterials.SequenceEqual(r.Source.sharedMaterials)))
                .Select(r => new PlayerAppearance { SourceMesh = RendererMesh(r.Source), Mesh = RendererMesh(r.Renderer), SourceMaterials = r.Source.sharedMaterials, Materials = r.Renderer.sharedMaterials }).ToArray();
        }

        static void SavePlayerRoot(string path, GameObject visual, PlayerAppearance[] appearances)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Object.DestroyImmediate(root.transform.Find("Visual").gameObject);
                var child = (GameObject)PrefabUtility.InstantiatePrefab(visual, root.scene);
                child.transform.SetParent(root.transform, false); child.name = "Visual";
                child.transform.localPosition = Vector3.zero; child.transform.localRotation = Quaternion.identity;
                int applied = 0;
                foreach (var renderer in child.GetComponentsInChildren<Renderer>(true))
                {
                    // A saved clothes/skin mesh can only be reused with its original geometry.
                    var appearance = appearances.FirstOrDefault(a => a.SourceMesh != null && a.SourceMesh == RendererMesh(renderer) && a.SourceMaterials.SequenceEqual(renderer.sharedMaterials));
                    if (appearance == null) continue;
                    renderer.sharedMaterials = appearance.Materials;
                    if (renderer is SkinnedMeshRenderer skin) skin.sharedMesh = appearance.Mesh;
                    else if (renderer.GetComponent<MeshFilter>() is MeshFilter filter)
                    { filter.sharedMesh = appearance.Mesh; PrefabUtility.RecordPrefabInstancePropertyModifications(filter); }
                    PrefabUtility.RecordPrefabInstancePropertyModifications(renderer); ++applied;
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(child.transform);
                PrefabUtility.RecordPrefabInstancePropertyModifications(child);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null) throw new IOException("플레이어 실행 루트 저장에 실패했습니다: " + path);
                if (appearances.Length > 0 && applied == 0)
                    Debug.LogWarning("새 플레이어 모델과 기존 색상용 메시/머티리얼이 호환되지 않아 원본 외형을 연결했습니다. 다른 플레이어 색상은 실행 루트에서 새 모델에 맞게 지정하세요: " + path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void ValidateRegistration(EntityEditorData data, ContainerInMap container)
        {
            var catalog = Catalog(container);
            if (data.Kind == EntityEditorKind.Player) PlayerRootPaths(container);
            if (EditorUtility.IsDirty(catalog)) throw new InvalidOperationException("공통 카탈로그의 미저장 변경을 먼저 저장하세요.");
            if (data.Kind == EntityEditorKind.Monster)
            {
                int id = data.VisualId;
                if (!data.Editing && ((container.MonsterVisuals != null && id < container.MonsterVisuals.Length && container.MonsterVisuals[id] != null && container.MonsterVisuals[id].RuntimeKeyIsValid()) ||
                    (container.MonsterProfiles != null && id < container.MonsterProfiles.Length && container.MonsterProfiles[id] != null && container.MonsterProfiles[id].RuntimeKeyIsValid()))
                    )
                    throw new InvalidOperationException("해당 몬스터 외형 ID는 클라이언트에서 이미 사용 중입니다.");
                if (!catalog.HasSkill(data.AttackSkillId)) throw new InvalidOperationException("공격 스킬이 클라이언트 공통 카탈로그에 없습니다.");
            }
            if (data.Kind == EntityEditorKind.Resource)
            {
                if (catalog.Item(data.ItemId) == null) throw new InvalidOperationException("지급 아이템이 클라이언트 공통 카탈로그에 없습니다.");
                var matches = (catalog.Visuals ?? Array.Empty<ItemVisualEntry>()).Where(v => v != null && v.Item == data.ItemId).ToArray();
                if (matches.Length > 1) throw new InvalidOperationException("공통 카탈로그의 아이템 외형 ID가 중복되어 있습니다.");
                if (matches.Length > 0 && (matches[0].Resource != null || matches[0].ResourceReference != null && matches[0].ResourceReference.RuntimeKeyIsValid()) && !data.ReplaceResourceVisual)
                    throw new InvalidOperationException("같은 지급 아이템의 채집물 외형이 있습니다. 공용 외형 교체에 동의하거나 다른 아이템을 선택하세요.");
            }
            if (data.Editing)
            {
                string visualGuid = data.Kind == EntityEditorKind.Player ? container.PlayerVisual?.AssetGUID : data.Kind == EntityEditorKind.Monster ? container.MonsterVisuals[data.VisualId]?.AssetGUID : null;
                if (data.Kind == EntityEditorKind.Resource)
                {
                    var entry = catalog.Visuals.Single(v => v != null && v.Item == data.ItemId);
                    visualGuid = entry.ResourceReference != null && entry.ResourceReference.RuntimeKeyIsValid() ? entry.ResourceReference.AssetGUID : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(entry.Resource));
                }
                if (visualGuid != AssetDatabase.AssetPathToGUID(data.SourceVisualPath)) throw new InvalidOperationException("엔티티 외형 등록이 바뀌었습니다. 다시 불러오세요.");
                if (data.Alive)
                {
                    var reference = data.Kind == EntityEditorKind.Player ? container.PlayerProfile : container.MonsterProfiles[data.VisualId];
                    if (reference?.AssetGUID != AssetDatabase.AssetPathToGUID(data.SourceProfilePath)) throw new InvalidOperationException("엔티티 Profile 등록이 바뀌었습니다. 다시 불러오세요.");
                }
            }
        }

        public static string Generate(EntityEditorData data)
        {
            Validate(data);
            string contentPath = MapEditorExport.ContentPath;
            byte[] previousContent = File.ReadAllBytes(contentPath);
            string updatedContent = new EntityContentFile(Encoding.UTF8.GetString(previousContent)).Compose(data);
            string scenePath = AssetDatabase.GetAssetPath(data.RegistrationScene);
            byte[] previousScene = File.ReadAllBytes(scenePath);
            var scene = SceneManager.GetSceneByPath(scenePath);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            Scene active = SceneManager.GetActiveScene();
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var addedEntries = new List<string>();
            var originalAssets = new Dictionary<string, byte[]>();
            var outputPaths = new[] { data.VisualPath, data.Alive ? data.ProfilePath : null, data.Alive ? data.ControllerPath : null, data.PlacementPath }
                .Concat(data.Kind == EntityEditorKind.Player ? Enumerable.Range(0, data.Weapons.Count).Select(i => WeaponPath(data, i)) : Array.Empty<string>())
                .Where(p => !string.IsNullOrEmpty(p)).Distinct().ToArray();
            foreach (string path in outputPaths) if (File.Exists(path)) originalAssets[path] = File.ReadAllBytes(path);
            ContainerInMap container = null;
            GameplayCatalog catalog = null;
            string containerJson = null, catalogJson = null;
            bool committed = false;
            var preview = EditorSceneManager.NewPreviewScene();
            GameObject visual = null, placement = null;
            try
            {
                if (opened) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                container = Container(scene);
                ValidateRegistration(data, container);
                catalog = Catalog(container);
                containerJson = EditorJsonUtility.ToJson(container);
                catalogJson = EditorJsonUtility.ToJson(catalog);
                var playerRoots = data.Kind == EntityEditorKind.Player ? PlayerRootPaths(container) : Array.Empty<string>();
                var appearances = playerRoots.Select(PlayerAppearances).ToArray();
                outputPaths = outputPaths.Concat(playerRoots).Distinct().ToArray();
                foreach (string path in playerRoots) originalAssets[path] = File.ReadAllBytes(path);
                EnsureFolder(data.Folder);
                string visualPath = data.VisualPath;
                var profile = data.Alive ? MakeProfile(data) : null;
                bool retainModel = data.Editing && AssetDatabase.GetAssetPath(data.Model) == data.SourceVisualPath;
                visual = retainModel ? Object.Instantiate(data.Model) : new GameObject(data.Name + "Visual");
                SceneManager.MoveGameObjectToScene(visual, preview);
                var model = retainModel ? visual : (GameObject)PrefabUtility.InstantiatePrefab(data.Model, preview);
                if (retainModel && !data.Alive && model.GetComponent<Renderer>() != null)
                {
                    visual = new GameObject(data.Name + "Visual"); SceneManager.MoveGameObjectToScene(visual, preview);
                    model.transform.SetParent(visual.transform, false);
                    model.transform.localPosition = data.VisualOffset; model.transform.localRotation = Quaternion.Euler(data.VisualEuler);
                    model.transform.localScale = data.SourceModelScale * data.VisualScale;
                }
                if (!retainModel)
                {
                    model.transform.SetParent(visual.transform, false);
                    model.transform.localPosition = data.Alive ? Vector3.zero : data.VisualOffset;
                    model.transform.localRotation = data.Alive ? Quaternion.identity : Quaternion.Euler(data.VisualEuler);
                    if (!data.Alive) model.transform.localScale *= data.VisualScale;
                }
                else if (!data.Alive && model.transform.childCount == 1 && model.GetComponent<Renderer>() == null)
                {
                    var child = model.transform.GetChild(0); child.localPosition = data.VisualOffset; child.localRotation = Quaternion.Euler(data.VisualEuler);
                    child.localScale = data.SourceModelScale * data.VisualScale;
                }
                model.SetActive(true);
                foreach (var animator in model.GetComponentsInChildren<Animator>(true))
                { animator.applyRootMotion = false; animator.fireEvents = false; }
                if (profile != null)
                {
                    var animator = model.GetComponentInChildren<Animator>(true) ?? model.AddComponent<Animator>();
                    if (data.Avatar != null) animator.avatar = data.Avatar;
                    animator.runtimeAnimatorController = profile.Controller;
                    animator.applyRootMotion = false; animator.fireEvents = false;
                }
                if (profile is PlayerVisualProfile playerProfile) ConfigureWeapons(visual, playerProfile);
                if (PrefabUtility.SaveAsPrefabAsset(visual, visualPath) == null) throw new IOException("Visual 프리팹 저장에 실패했습니다.");
                Object.DestroyImmediate(visual); visual = null;
                AddAddressable(visualPath, settings, addedEntries);
                if (profile != null) AddAddressable(AssetDatabase.GetAssetPath(profile), settings, addedEntries);
                if (data.Kind != EntityEditorKind.Player && !string.IsNullOrEmpty(data.PlacementPath))
                {
                    placement = new GameObject(data.Name + "Placement");
                    SceneManager.MoveGameObjectToScene(placement, preview);
                    var child = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(visualPath), preview);
                    child.transform.SetParent(placement.transform, false);
                    if (profile != null)
                    {
                        child.transform.localPosition = profile.VisualOffset;
                        child.transform.localRotation = Quaternion.Euler(profile.VisualEuler);
                        child.transform.localScale *= profile.VisualScale;
                    }
                    var marker = placement.AddComponent<MapPlacement>();
                    marker.Kind = data.Kind == EntityEditorKind.Monster ? MapPlacementKind.Monster : MapPlacementKind.Resource;
                    marker.DefinitionId = data.DefinitionId;
                    marker.InstanceId = data.PlacementInstanceId;
                    marker.AlignRendererBottom = data.AlignRendererBottom;
                    marker.HeightOffset = data.HeightOffset;
                    if (PrefabUtility.SaveAsPrefabAsset(placement, data.PlacementPath) == null) throw new IOException("배치용 프리팹 저장에 실패했습니다.");
                    Object.DestroyImmediate(placement); placement = null;
                }
                for (int i = 0; i < playerRoots.Length; ++i)
                {
                    SavePlayerRoot(playerRoots[i], AssetDatabase.LoadAssetAtPath<GameObject>(visualPath), appearances[i]);
                    AddAddressable(playerRoots[i], settings, addedEntries);
                }
                Register(data, container, catalog, visualPath, profile);
                SaveReferences(catalog, settings, data.Kind == EntityEditorKind.Resource);
                if (profile != null)
                { AssetDatabase.SaveAssetIfDirty(profile.Controller); AssetDatabase.SaveAssetIfDirty(profile); }
                // 검증 후 외부에서 수정한 원본을 덮어쓰지 않는다.
                if (!File.ReadAllBytes(contentPath).SequenceEqual(previousContent)) throw new IOException("생성 중 서버 콘텐츠 파일이 변경됐습니다. 다시 검증하세요.");
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("등록 씬 저장에 실패했습니다.");
                WriteContent(contentPath, updatedContent);
                if (data.Editing)
                {
                    data.SourceContent = File.ReadAllText(contentPath);
                    if (data.Kind == EntityEditorKind.Player) data.SourceWeaponPaths = Enumerable.Range(0, data.Weapons.Count).Select(i => WeaponPath(data, i)).ToArray();
                    data.SourceAssetHashes = Fingerprints(data);
                }
                committed = true;
                return visualPath;
            }
            catch
            {
                if (!committed)
                {
                    if (container != null && containerJson != null) EditorJsonUtility.FromJsonOverwrite(containerJson, container);
                    if (data.Kind == EntityEditorKind.Resource && catalog != null && catalogJson != null)
                    { EditorJsonUtility.FromJsonOverwrite(catalogJson, catalog); EditorUtility.SetDirty(catalog); }
                    foreach (string guid in addedEntries) settings.RemoveAssetEntry(guid);
                    SaveReferences(catalog, settings, data.Kind == EntityEditorKind.Resource);
                    // Restore consumers before removing a newly generated nested Visual.
                    foreach (var asset in originalAssets)
                    {
                        File.WriteAllBytes(asset.Key, asset.Value);
                        AssetDatabase.ImportAsset(asset.Key, ImportAssetOptions.ForceUpdate);
                    }
                    foreach (string path in outputPaths.Where(p => !originalAssets.ContainsKey(p)))
                        if (AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
                    if (!data.Editing && Directory.Exists(data.Folder)) AssetDatabase.DeleteAsset(data.Folder);
                    if (!opened && scene.IsValid() && scene.isLoaded) EditorSceneManager.SaveScene(scene);
                    File.WriteAllBytes(scenePath, previousScene);
                }
                throw;
            }
            finally
            {
                if (visual != null) Object.DestroyImmediate(visual);
                if (placement != null) Object.DestroyImmediate(placement);
                EditorSceneManager.ClosePreviewScene(preview);
                if (opened && scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
            }
        }

        static string WeaponPath(EntityEditorData data, int index) => data.Weapons[index].Source != null
            ? AssetDatabase.GetAssetPath(data.Weapons[index].Source) : data.Folder + "/Weapon" + index + ".asset";

        public static void ConfigureWeapons(GameObject visual, PlayerVisualProfile profile)
        {
            var oldWeapons = visual.GetComponentsInChildren<WeaponLocate>(true);
            foreach (var old in oldWeapons) Object.DestroyImmediate(old.gameObject);
            var animator = visual.GetComponentInChildren<Animator>(true);
            for (int i = 0; i < profile.Weapons.Length; i++)
            {
                var entry = profile.Weapons[i];
                var instance = Object.Instantiate(entry.Model.gameObject, visual.transform);
                instance.name = entry.Model.name;
                var weapon = instance.GetComponent<WeaponLocate>();
                weapon.Animation = entry.Animation;
                weapon.Bind(animator);
                if (weapon.Back == null || weapon.Hand == null)
                    throw new InvalidOperationException("무기의 BackBone/HandBone이 모델 뼈대와 일치하지 않습니다: " + entry.Model.name);
                weapon.Apply(false);
                instance.SetActive(i == profile.DefaultWeapon);
            }
        }

        static ActionVisualProfile MakeProfile(EntityEditorData data)
        {
            ActionVisualProfile profile = data.Kind == EntityEditorKind.Player
                ? (ActionVisualProfile)ScriptableObject.CreateInstance<PlayerVisualProfile>()
                : ScriptableObject.CreateInstance<MonsterVisualProfile>();
            profile.name = data.Name + "Profile";
            profile.VisualOffset = data.VisualOffset; profile.VisualEuler = data.VisualEuler; profile.VisualScale = data.VisualScale;
            profile.DeadHeightOffset = data.DeadHeightOffset;
            profile.Idle = data.Idle; profile.Run = data.Run; profile.Damaged = data.Hit;
            profile.Dead = data.Dead; profile.Attack = data.Skills[0];
            if (profile is PlayerVisualProfile player)
            {
                player.Gather = data.Gather; player.Craft = data.Craft; player.Success = data.Success; player.Knockback = data.Knockback;
                player.DefaultWeapon = data.WeaponIndex;
                player.Weapons = data.Weapons.Select((w, i) =>
                {
                    var animation = ScriptableObject.CreateInstance<WeaponAnimation>();
                    animation.name = w.Model.name + "Animation";
                    animation.CombatIdle = w.CombatIdle; animation.CombatRun = w.CombatRun;
                    animation.Idle = data.Idle; animation.Run = data.Run;
                    animation.Skills = (AnimationClip[])w.Skills.Clone();
                    return new PlayerVisualProfile.WeaponEntry { Model = w.Model, Animation = SaveAsset(animation, WeaponPath(data, i)) };
                }).ToArray();
            }
            profile.HitEffect = data.HitEffect;
            profile.RunEffect = data.RunEffect;
            profile.RunEffectOffset = data.RunEffectOffset; profile.RunEffectScale = data.RunEffectScale;
            if (data.Kind == EntityEditorKind.Monster)
            {
                profile.ExperienceEffect = data.ExperienceEffect;
                profile.SwingEffect = data.SwingEffect;
                profile.SwingEffectOffset = data.SwingEffectOffset; profile.SwingEffectRotation = data.SwingEffectRotation; profile.SwingEffectScale = data.SwingEffectScale;
                profile.SwingCue = data.SwingCue;
            }
            profile.HitEffectOffset = data.HitEffectOffset; profile.HitEffectRotation = data.HitEffectRotation; profile.HitEffectScale = data.HitEffectScale;
            profile.EffectOffset = data.EffectOffset; profile.AttackImpactNormalized = data.AttackImpactNormalized;
            var controller = new AnimatorOverrideController(AssetDatabase.LoadAssetAtPath<AnimatorController>(SharedControllerPath));
            controller.name = data.Name + "Animator";
            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            controller.GetOverrides(overrides);
            for (int i = 0; i < overrides.Count; ++i) overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, data.Clip(overrides[i].Key.name));
            controller.ApplyOverrides(overrides);
            profile.Controller = SaveAsset(controller, data.ControllerPath);
            return SaveAsset(profile, data.ProfilePath);
        }

        static T SaveAsset<T>(T value, string path) where T : Object
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null && existing.GetType() != value.GetType())
            { AssetDatabase.CreateAsset(value, path); return value; }
            if (existing == null) { AssetDatabase.CreateAsset(value, path); return value; }
            value.name = existing.name;
            EditorUtility.CopySerialized(value, existing); Object.DestroyImmediate(value);
            EditorUtility.SetDirty(existing); AssetDatabase.SaveAssetIfDirty(existing); return existing;
        }

        static void Register(EntityEditorData data, ContainerInMap container, GameplayCatalog catalog, string visualPath, ActionVisualProfile profile)
        {
            var visual = new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(visualPath));
            var profileRef = profile == null ? null : new AssetReferenceT<ActionVisualProfile>(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(profile)));
            if (data.Kind == EntityEditorKind.Player)
            { container.PlayerVisual = visual; container.PlayerProfile = profileRef; }
            else if (data.Kind == EntityEditorKind.Monster)
            {
                int size = Math.Max(data.VisualId + 1, Math.Max(container.MonsterVisuals?.Length ?? 0, container.MonsterProfiles?.Length ?? 0));
                Array.Resize(ref container.MonsterVisuals, size); Array.Resize(ref container.MonsterProfiles, size);
                container.MonsterVisuals[data.VisualId] = visual; container.MonsterProfiles[data.VisualId] = profileRef;
            }
            else
            {
                var list = (catalog.Visuals ?? Array.Empty<ItemVisualEntry>()).ToList();
                var entry = list.FirstOrDefault(v => v != null && v.Item == data.ItemId);
                if (entry == null) { entry = new ItemVisualEntry { Item = data.ItemId }; list.Add(entry); }
                entry.ResourceReference = visual;
                entry.Resource = AssetDatabase.LoadAssetAtPath<GameObject>(visualPath);
                catalog.Visuals = list.ToArray();
                EditorUtility.SetDirty(catalog);
            }
            EditorUtility.SetDirty(container);
            EditorSceneManager.MarkSceneDirty(container.gameObject.scene);
        }

        static void AddAddressable(string path, AddressableAssetSettings settings, List<string> added)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (settings.FindAssetEntry(guid) != null) return;
            if (settings.CreateOrMoveEntry(guid, settings.DefaultGroup) == null) throw new InvalidOperationException("Addressables 등록 실패: " + path);
            added.Add(guid);
        }

        static void SaveReferences(GameplayCatalog catalog, AddressableAssetSettings settings, bool saveCatalog)
        {
            if (saveCatalog && catalog != null) AssetDatabase.SaveAssetIfDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(settings.DefaultGroup);
        }

        static void WriteContent(string path, string text)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { File.WriteAllText(temporary, text, new UTF8Encoding(false)); File.Replace(temporary, path, null); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/'));
            EnsureFolder(parent);
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, Path.GetFileName(path)))) throw new IOException("폴더 생성 실패: " + path);
        }

        [MenuItem("Tools/EverWind/Rebuild Addressables")]
        public static void BuildContent()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("편집 모드에서 빌드하세요.");
            var unsavedScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(scene => scene.isDirty).Select(scene => scene.name).ToArray();
            if (unsavedScenes.Length > 0)
                throw new InvalidOperationException("Addressables 빌드 전에 미저장 씬을 저장하세요. " + string.Join(", ", unsavedScenes));
            AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
            if (result == null || !string.IsNullOrEmpty(result.Error)) throw new InvalidOperationException(result?.Error ?? "콘텐츠 빌드 결과가 없습니다.");
        }
    }
}
