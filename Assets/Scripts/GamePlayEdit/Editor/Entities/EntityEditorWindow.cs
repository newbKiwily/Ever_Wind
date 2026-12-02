using System;
using System.Globalization;
using System.Linq;
using EverWind.Gameplay;
using UnityEditor;
using UnityEngine;

namespace EverWind.EntityEditing
{
    public sealed class EntityEditorWindow : EditorWindow
    {
        [SerializeField] EntityEditorData data = new EntityEditorData();
        [SerializeField] int step;
        [SerializeField] string generatedPath;
        Vector2 scroll;
        string feedback;
        MessageType feedbackType;
        bool busy;
        ActionVisualProfile template;
        [SerializeField] bool editExisting;
        [SerializeField] int existingId = 1;
        EntityPreview preview;
        int previewSlot;
        float previewTime, previewSpeed = 1;
        bool previewPlaying;
        double previewUpdated;
        string previewError;

        [MenuItem("Tools/EverWind/Entity Editor")]
        public static void Open() => GetWindow<EntityEditorWindow>("EverWind 엔티티 편집기");

        void OnEnable()
        {
            minSize = new Vector2(440, 540);
            if (data == null) data = new EntityEditorData();
            if (data.RegistrationScene == null) data.RegistrationScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(EntityEditorGenerate.DefaultScenePath);
            previewUpdated = EditorApplication.timeSinceStartup;
            EditorApplication.update += UpdatePreview;
        }

        void OnDisable() { EditorApplication.update -= UpdatePreview; ReleasePreview(); }
        void OnProjectChange() { ReleasePreview(); Repaint(); }
        void ReleasePreview() { previewPlaying = false; preview?.Dispose(); preview = null; previewError = null; }
        void UpdatePreview()
        {
            double now = EditorApplication.timeSinceStartup;
            if (step != 2 || !data.Alive || EditorApplication.isPlayingOrWillChangePlaymode || busy)
            { if (preview != null) ReleasePreview(); }
            else if (previewPlaying)
            {
                previewTime += (float)Math.Min(now - previewUpdated, .1) * previewSpeed;
                float end = EntityPreview.Duration(data, previewSlot);
                if (previewTime >= end) { previewTime = end; previewPlaying = false; }
            }
            previewUpdated = now;
            if (step == 2 && data.Alive) Repaint();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("엔티티 제작", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("1. 종류 선택  →  2. 모델 삽입  →  3. 설정 및 생성", EditorStyles.miniLabel);
            if (busy) EditorGUILayout.HelpBox("처리 중입니다. 콘텐츠 빌드가 끝날 때까지 기다려 주세요.", MessageType.Info);
            using (new EditorGUI.DisabledScope(busy || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
            {
                using (var view = new EditorGUILayout.ScrollViewScope(scroll))
                {
                    scroll = view.scrollPosition;
                    if (step == 0) DrawKind();
                    else if (step == 1) DrawModel();
                    else DrawSettings();
                    if (!string.IsNullOrEmpty(feedback)) EditorGUILayout.HelpBox(feedback, feedbackType);
                    if (!string.IsNullOrEmpty(generatedPath))
                    {
                        if (GUILayout.Button("생성 폴더 보기")) EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<DefaultAsset>(System.IO.Path.GetDirectoryName(generatedPath).Replace('\\', '/')));
                        if (GUILayout.Button("Addressables 콘텐츠 빌드 다시 실행")) Queue(() =>
                        {
                            EntityEditorGenerate.BuildContent();
                            Message("콘텐츠 빌드 완료. 서버는 다시 빌드해 콘텐츠를 복사한 뒤 재시작하세요.", MessageType.Info);
                        });
                    }
                }
            }
        }

        void DrawKind()
        {
            EditorGUILayout.Space(12);
            editExisting = GUILayout.Toolbar(editExisting ? 1 : 0, new[] { "새 엔티티", "기존 엔티티 수정" }) == 1;
            EditorGUILayout.LabelField("만들 엔티티의 종류를 선택하세요.");
            int choice = GUILayout.SelectionGrid((int)data.Kind, new[] { "채집물", "플레이어", "몬스터" }, 3, GUILayout.Height(42));
            data.Kind = (EntityEditorKind)choice;
            if (editExisting)
            {
                data.RegistrationScene = (SceneAsset)EditorGUILayout.ObjectField("등록 씬", data.RegistrationScene, typeof(SceneAsset), false);
                if (data.Kind != EntityEditorKind.Player) existingId = EditorGUILayout.IntField("기존 정의 ID", existingId);
                EditorGUILayout.HelpBox("저장된 등록 씬과 서버 정의에서 모델·Profile·수치를 불러옵니다. 저장 전에는 원본을 수정하지 않습니다. 기존 이름과 ID는 유지합니다.", MessageType.Info);
                if (GUILayout.Button("기존 엔티티 불러오기", GUILayout.Height(30))) Queue(() =>
                {
                    var loaded = EntityEditorGenerate.Load(data.Kind, existingId, data.RegistrationScene);
                    ReleasePreview(); data = loaded; previewTime = 0; step = 2; feedback = null; generatedPath = null;
                });
                return;
            }
            EditorGUILayout.HelpBox(data.Kind == EntityEditorKind.Player
                ? "플레이어는 현재 공통 외형과 기본 공격력·방어력을 교체합니다. 맵 배치용 프리팹은 만들지 않습니다."
                : "게임용 Visual 프리팹과 맵 에디터에서 드래그할 배치용 프리팹을 생성합니다.", MessageType.Info);
            if (GUILayout.Button("다음: 모델 삽입", GUILayout.Height(30))) Queue(() =>
            {
                data = new EntityEditorData { Kind = data.Kind, RegistrationScene = data.RegistrationScene };
                var content = EntityContentFile.Read();
                if (data.Kind != EntityEditorKind.Player) data.DefinitionId = content.NextId(data.Kind == EntityEditorKind.Monster ? "monster" : "resource");
                data.VisualId = content.NextVisualId();
                if (data.Kind == EntityEditorKind.Player)
                {
                    var p = content.Rows("player").Single();
                    data.Attack = int.Parse(p[1], CultureInfo.InvariantCulture);
                    data.Defence = int.Parse(p[2], CultureInfo.InvariantCulture);
                    EntityEditorGenerate.LoadSkillFallbacks(data);
                }
                step = 1; feedback = null; generatedPath = null;
            });
        }

        void DrawModel()
        {
            EditorGUILayout.Space(10);
            data.Name = EditorGUILayout.TextField("생성 이름", data.Name);
            data.Model = (GameObject)EditorGUILayout.ObjectField("모델 / 외형 프리팹", data.Model, typeof(GameObject), false);
            EditorGUILayout.HelpBox("Project의 FBX 또는 외형 전용 프리팹을 넣으세요. 게임플레이 스크립트가 포함된 프리팹은 검증에서 거절합니다.", MessageType.Info);
            Rect previewRect = GUILayoutUtility.GetRect(180, 180, GUILayout.ExpandWidth(true));
            if (data.Model != null)
            {
                var image = AssetPreview.GetAssetPreview(data.Model);
                if (image != null) GUI.DrawTexture(previewRect, image, ScaleMode.ScaleToFit);
                else if (AssetPreview.IsLoadingAssetPreview(data.Model.GetInstanceID())) Repaint();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("이전")) Queue(() => { step = 0; feedback = null; });
                using (new EditorGUI.DisabledScope(data.Model == null))
                    if (GUILayout.Button("다음: 종류별 설정")) Queue(() => { step = 2; feedback = null; });
            }
        }

        void DrawSettings()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("종류: " + new[] { "채집물", "플레이어", "몬스터" }[(int)data.Kind], EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(data.Editing)) data.Name = EditorGUILayout.TextField("생성 이름", data.Name);
            data.Model = (GameObject)EditorGUILayout.ObjectField("모델 / 교체할 외형", data.Model, typeof(GameObject), false);
            if (data.Editing) EditorGUILayout.HelpBox("기존 엔티티 수정 중: " + data.SourceVisualPath + "\n저장하면 이 외형을 참조하는 엔티티에 함께 적용됩니다. 이미 추출한 맵의 배치·충돌 파일은 자동 재추출하지 않습니다.", MessageType.Info);
            Section("외형 보정");
            data.VisualOffset = EditorGUILayout.Vector3Field("위치", data.VisualOffset);
            data.VisualEuler = EditorGUILayout.Vector3Field("회전", data.VisualEuler);
            data.VisualScale = EditorGUILayout.FloatField("크기 배율", data.VisualScale);
            if (data.Alive) DrawAnimation();
            Section("서버 기준 데이터");
            if (data.Kind != EntityEditorKind.Player)
            {
                using (new EditorGUI.DisabledScope(data.Editing)) data.DefinitionId = EditorGUILayout.IntField("정의 ID", data.DefinitionId);
                data.Radius = EditorGUILayout.FloatField("서버 반경", data.Radius);
            }
            if (data.Kind == EntityEditorKind.Resource)
            {
                using (new EditorGUI.DisabledScope(data.Editing)) data.ItemId = EditorGUILayout.IntField("지급 아이템 ID", data.ItemId);
                data.Capacity = EditorGUILayout.IntField("채집량", data.Capacity);
                data.GatherTime = EditorGUILayout.FloatField("채집 시간(초)", data.GatherTime);
                data.RefillDelay = EditorGUILayout.FloatField("리필 지연(초)", data.RefillDelay);
                EditorGUILayout.HelpBox("현재 게임은 지급 아이템 ID로 채집물 외형을 찾습니다. 같은 아이템의 모든 채집물이 이 외형을 공유합니다. Animator·전투 Profile은 필요하지 않습니다.", MessageType.Info);
                data.ReplaceResourceVisual = EditorGUILayout.Toggle("기존 공용 채집물 외형 교체", data.ReplaceResourceVisual);
            }
            else
            {
                data.Attack = EditorGUILayout.IntField("기본 공격력", data.Attack);
                data.Defence = EditorGUILayout.IntField("기본 방어력", data.Defence);
                if (data.Kind == EntityEditorKind.Monster)
                {
                    using (new EditorGUI.DisabledScope(data.Editing)) data.VisualId = EditorGUILayout.IntField("클라이언트 외형 ID", data.VisualId);
                    data.MoveSpeed = EditorGUILayout.FloatField("이동 속도", data.MoveSpeed);
                    data.MaxHp = EditorGUILayout.IntField("최대 HP", data.MaxHp);
                    data.Experience = EditorGUILayout.IntField("처치 경험치", data.Experience);
                    data.AttackSkillId = EditorGUILayout.IntField("공격 스킬 ID", data.AttackSkillId);
                    data.AttackCooldown = EditorGUILayout.FloatField("공격 주기(초)", data.AttackCooldown);
                    data.RespawnSeconds = EditorGUILayout.FloatField("리스폰 시간(초, 0은 비활성)", data.RespawnSeconds);
                }
                else EditorGUILayout.HelpBox("플레이어 공통 외형과 player 행을 교체합니다. 개인 레벨·장비·성장 저장값과 기존 HP·이동속도는 그대로 사용합니다.", MessageType.Warning);
            }
            if (data.Kind != EntityEditorKind.Player)
            {
                Section("맵 배치 기본값");
                data.AlignRendererBottom = EditorGUILayout.Toggle("모델 바닥을 지면에 맞춤", data.AlignRendererBottom);
                data.HeightOffset = EditorGUILayout.FloatField("배치 높이 보정", data.HeightOffset);
            }
            Section("출력 및 등록");
            using (new EditorGUI.DisabledScope(data.Editing)) data.RegistrationScene = (SceneAsset)EditorGUILayout.ObjectField("ContainerInMap 등록 씬", data.RegistrationScene, typeof(SceneAsset), false);
            EditorGUILayout.LabelField("생성 폴더", data.Folder, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.HelpBox("Generate는 새 프리팹·외형 참조·서버 정의를 저장하고 Addressables 콘텐츠를 자동 빌드합니다. 생성한 프리팹은 맵 편집기에서 바로 드래그할 수 있으며, 실제 맵 배치는 맵 추출 시 저장됩니다. 서버는 다시 빌드해 콘텐츠를 실행 폴더에 복사한 뒤 재시작하세요.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(data.Editing ? "이전: 기존 엔티티 선택" : "이전: 모델")) Queue(() => { step = data.Editing ? 0 : 1; feedback = null; });
                if (GUILayout.Button("오류 검사")) Queue(() =>
                {
                    EntityEditorGenerate.Validate(data);
                    Message("입력·서버 참조·등록 경로 검사 통과. 파일은 생성하지 않았습니다.", MessageType.Info);
                });
            }
            using (new EditorGUI.DisabledScope(!data.Editing && !string.IsNullOrEmpty(generatedPath)))
                if (GUILayout.Button(data.Editing ? "수정 저장 · 저장 후 자동 빌드" : "Generate · 생성 후 자동 빌드", GUILayout.Height(34))) Queue(Generate);
            if (!string.IsNullOrEmpty(generatedPath) && GUILayout.Button("새 엔티티 만들기")) Queue(() =>
            {
                data = new EntityEditorData { RegistrationScene = data.RegistrationScene };
                step = 0; editExisting = false; generatedPath = null; feedback = null; template = null;
            });
        }

        void DrawAnimation()
        {
            Section("Animator · ActionVisualProfile");
            template = (ActionVisualProfile)EditorGUILayout.ObjectField("기존 Profile에서 복사(선택)", template, typeof(ActionVisualProfile), false);
            using (new EditorGUI.DisabledScope(template == null))
                if (GUILayout.Button("Profile의 클립·연출값 가져오기")) Queue(CopyProfile);
            data.Avatar = (Avatar)EditorGUILayout.ObjectField("Avatar(생략: 모델 설정)", data.Avatar, typeof(Avatar), false);
            data.Idle = Clip("대기 *", data.Idle);
            data.Run = Clip("이동 *", data.Run);
            if (data.Skills == null || data.Skills.Length != 5) Array.Resize(ref data.Skills, 5);
            data.Skills[0] = Clip("기본 공격 / Skill1 *", data.Skills[0]);
            if (data.Kind == EntityEditorKind.Player)
            {
                data.Gather = Clip("채집 *", data.Gather);
                data.Craft = Clip("제작(생략: 채집)", data.Craft);
                data.Success = Clip("성공(생략: 대기)", data.Success);
                data.Knockback = Clip("넉백(생략: 피격)", data.Knockback);
                DrawWeapons();
            }
            data.Hit = Clip("피격 *", data.Hit);
            data.Dead = Clip("사망 *", data.Dead);
            data.DeadHeightOffset = EditorGUILayout.FloatField("사망 높이 보정", data.DeadHeightOffset);
            data.RunEffect = (GameObject)EditorGUILayout.ObjectField("달리기 파티클", data.RunEffect, typeof(GameObject), false);
            data.RunEffectOffset = EditorGUILayout.Vector3Field("달리기 파티클 위치 XYZ", data.RunEffectOffset);
            data.RunEffectScale = EditorGUILayout.Vector3Field("달리기 파티클 스케일 XYZ", data.RunEffectScale);
            if (data.Kind == EntityEditorKind.Monster)
            {
                data.ExperienceEffect = (GameObject)EditorGUILayout.ObjectField("사망 경험치 파티클", data.ExperienceEffect, typeof(GameObject), false);
                data.SwingEffect = (GameObject)EditorGUILayout.ObjectField("공격 이펙트", data.SwingEffect, typeof(GameObject), false);
                data.SwingEffectOffset = EditorGUILayout.Vector3Field("공격 파티클 위치 XYZ", data.SwingEffectOffset);
                data.SwingEffectRotation = EditorGUILayout.Vector3Field("공격 파티클 회전 XYZ", data.SwingEffectRotation);
                data.SwingEffectScale = EditorGUILayout.Vector3Field("공격 파티클 스케일 XYZ", data.SwingEffectScale);
                data.SwingCue = EditorGUILayout.FloatField(new GUIContent("공격 이펙트 지연(클립 초)", "원본 공격 클립 기준 시각입니다. 게임에서는 서버 공격 시간에 맞춰 모션과 같은 비율로 조정합니다."), data.SwingCue);
            }
            data.HitEffect = (GameObject)EditorGUILayout.ObjectField("피격 이펙트", data.HitEffect, typeof(GameObject), false);
            data.HitEffectOffset = EditorGUILayout.Vector3Field("피격 파티클 위치 XYZ", data.HitEffectOffset);
            data.HitEffectRotation = EditorGUILayout.Vector3Field("피격 파티클 회전 XYZ", data.HitEffectRotation);
            data.HitEffectScale = EditorGUILayout.Vector3Field("피격 파티클 스케일 XYZ", data.HitEffectScale);
            data.EffectOffset = EditorGUILayout.Vector3Field("파티클 공통 기준 위치", data.EffectOffset);
            data.AttackImpactNormalized = EditorGUILayout.Slider("타격 표현 비율", data.AttackImpactNormalized, .05f, .95f);
            DrawSimulation();
            EditorGUILayout.HelpBox("* 표시는 필수입니다. 기존 공통 Animator에 클립을 연결합니다. Root Motion과 애니메이션 이벤트는 끄며, 실제 피해·채집 판정은 서버가 유지합니다. Generic 클립은 모델과 같은 리그를 사용하세요.", MessageType.Info);
        }

        void DrawWeapons()
        {
            Section("무기별 전투 애니메이션");
            if (data.Weapons.Count > 0)
            {
                int index = EditorGUILayout.Popup("기본·미리보기 무기", Mathf.Clamp(data.WeaponIndex, 0, data.Weapons.Count - 1),
                    data.Weapons.Select(w => w.Model != null ? w.Model.name : "무기 선택").ToArray());
                if (index != data.WeaponIndex) { data.WeaponIndex = index; previewTime = 0; ReleasePreview(); }
            }
            for (int i = 0; i < data.Weapons.Count; i++)
            {
                var weapon = data.Weapons[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var model = (WeaponLocate)EditorGUILayout.ObjectField("무기(WeaponLocate)", weapon.Model, typeof(WeaponLocate), false);
                    var source = (WeaponAnimation)EditorGUILayout.ObjectField("애니메이션 자산", weapon.Source, typeof(WeaponAnimation), false);
                    if (model != weapon.Model || source != weapon.Source)
                    {
                        if (source == null && model != null) source = model.Animation;
                        weapon = EntityEditorData.WeaponData.Load(model, source);
                        data.Weapons[i] = weapon;
                        ReleasePreview();
                    }
                    weapon.CombatIdle = Clip("전투 대기", weapon.CombatIdle);
                    weapon.CombatRun = Clip("전투 달리기", weapon.CombatRun);
                    if (weapon.Skills == null || weapon.Skills.Length != 5) Array.Resize(ref weapon.Skills, 5);
                    for (int slot = 0; slot < 5; slot++) weapon.Skills[slot] = Clip(SkillDefinition.AnimationState(slot + 1), weapon.Skills[slot]);
                    if (GUILayout.Button("무기 제거"))
                    {
                        data.Weapons.RemoveAt(i);
                        data.WeaponIndex = Mathf.Clamp(data.WeaponIndex, 0, Mathf.Max(0, data.Weapons.Count - 1));
                        ReleasePreview();
                        return;
                    }
                }
            }
            if (GUILayout.Button("무기 추가")) data.Weapons.Add(new EntityEditorData.WeaponData());
        }

        void CopyProfile()
        {
            ReleasePreview();
            EntityEditorGenerate.CopyProfile(data, template);
            Message("Profile 설정을 가져왔습니다. 모델에 맞는 클립·Avatar인지 확인하세요.", MessageType.Info);
        }

        void Generate()
        {
            ReleasePreview();
            generatedPath = EntityEditorGenerate.Generate(data);
            try
            {
                EntityEditorGenerate.BuildContent();
                Message("생성·등록·콘텐츠 빌드 완료: " + generatedPath, MessageType.Info);
            }
            catch (Exception e)
            {
                Message("생성·등록은 완료했지만 콘텐츠 빌드에 실패했습니다. 원인을 해결한 뒤 빌드 다시 실행을 누르세요.\n" + e.Message, MessageType.Error);
            }
        }

        void DrawSimulation()
        {
            Section("애니메이션 · 파티클 시뮬레이션");
            int[] slots = data.Kind == EntityEditorKind.Player ? Enumerable.Range(0, EntityPreview.States.Length).ToArray() : new[] { 0, 7, 8, 12, 14 };
            int selected = slots[EditorGUILayout.Popup("동작", Mathf.Max(0, Array.IndexOf(slots, previewSlot)), slots.Select(i => EntityPreview.States[i]).ToArray())];
            if (selected != previewSlot) { previewSlot = selected; previewTime = 0; }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(previewPlaying ? "일시정지" : "재생"))
                {
                    if (!previewPlaying && previewTime >= EntityPreview.Duration(data, previewSlot)) previewTime = 0;
                    previewPlaying = !previewPlaying;
                }
                if (GUILayout.Button("처음부터")) { previewTime = 0; previewPlaying = false; }
                previewSpeed = EditorGUILayout.Slider("배속", previewSpeed, .1f, 2);
            }
            previewTime = EditorGUILayout.Slider("시간(초)", previewTime, 0, EntityPreview.Duration(data, previewSlot));
            EditorGUILayout.HelpBox("선택한 무기와 동작을 재생합니다. 클립과 설정은 생성·수정 저장을 누를 때 반영됩니다.", MessageType.Info);
            Rect rect = GUILayoutUtility.GetRect(100, 300, GUILayout.ExpandWidth(true));
            if (!string.IsNullOrEmpty(previewError))
            {
                EditorGUI.HelpBox(rect, previewError, MessageType.Warning);
                if (GUILayout.Button("미리보기 다시 시작")) ReleasePreview();
                return;
            }
            try
            {
                if (preview == null) preview = new EntityPreview();
                preview.Evaluate(data, previewSlot, previewTime); preview.Draw(rect, data.Kind == EntityEditorKind.Monster);
            }
            catch (Exception e) when (!(e is ExitGUIException))
            { ReleasePreview(); previewError = "미리보기 오류: " + e.Message; }
        }

        void Queue(Action action)
        {
            busy = true;
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                try { action(); }
                catch (Exception e) { Message(e.Message, MessageType.Error); }
                finally { busy = false; Repaint(); }
            };
        }

        void Message(string text, MessageType type) { feedback = text; feedbackType = type; }
        static AnimationClip Clip(string label, AnimationClip value) => (AnimationClip)EditorGUILayout.ObjectField(label, value, typeof(AnimationClip), false);
        static void Section(string title) { EditorGUILayout.Space(10); EditorGUILayout.LabelField(title, EditorStyles.boldLabel); }
    }
}
