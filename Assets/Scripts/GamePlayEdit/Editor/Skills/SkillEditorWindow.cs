using System;
using System.Globalization;
using System.IO;
using System.Linq;
using EverWind.EntityEditing;
using EverWind.Gameplay;
using UnityEditor;
using UnityEngine;

namespace EverWind.SkillEditing
{
    public sealed class SkillEditorWindow : EditorWindow
    {
        [SerializeField] SkillEditorData data = new SkillEditorData();
        [SerializeField] SkillDefinition selected;
        [SerializeField] int type;
        [SerializeField] Vector3 previewTarget = new Vector3(0, .75f, 2);
        SkillPreview preview;
        Vector2 scroll;
        float time, speed = 1;
        bool playing, busy;
        double updated;
        string feedback;
        string previewError;
        MessageType feedbackType;
        Action pending;

        float PreviewDuration => data.Draft is BuffSkill buff ? Mathf.Max(buff.AttackDuration, buff.BuffTime + buff.BuffDuration) : data.Draft.AttackDuration;

        [MenuItem("Tools/EverWind/Skill Editor")]
        public static void Open() => GetWindow<SkillEditorWindow>("EverWind 스킬");
        void OnEnable()
        {
            minSize = new Vector2(780, 680);
            busy = false; playing = false; previewError = null;
            if (data == null) data = new SkillEditorData();
            if (data.Catalog == null) data.Catalog = AssetDatabase.LoadAssetAtPath<GameplayCatalog>(SkillEditorGenerate.CatalogPath);
            EditorApplication.update += UpdatePreview; EditorApplication.playModeStateChanged += PlayModeChanged;
            updated = EditorApplication.timeSinceStartup;
        }
        void OnDisable() { EditorApplication.update -= UpdatePreview; EditorApplication.playModeStateChanged -= PlayModeChanged; pending = null; busy = false; ReleasePreview(); }
        void OnDestroy() { Discard(); }
        void PlayModeChanged(PlayModeStateChange _) { playing = false; ReleasePreview(); }
        void OnProjectChange() { ReleasePreview(); Repaint(); }
        void ReleasePreview() { preview?.Dispose(); preview = null; previewError = null; }
        void Discard() { if (data?.Draft != null && !EditorUtility.IsPersistent(data.Draft)) DestroyImmediate(data.Draft); }
        void UpdatePreview()
        {
            if (pending != null)
            {
                var action = pending; pending = null;
                try { action(); }
                catch (Exception e) { feedback = e.Message; feedbackType = MessageType.Error; }
                finally { busy = false; Repaint(); }
            }
            double now = EditorApplication.timeSinceStartup;
            if (playing && data.Draft != null)
            {
                time += (float)Math.Min(now - updated, .1) * speed;
                if (time >= PreviewDuration) { time = PreviewDuration; playing = false; }
            }
            updated = now;
            if (data.Draft != null && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling) Repaint();
        }
        void Run(Action action)
        {
            if (busy) return;
            pending = action; busy = true;
        }
        void New()
        {
            var next = SkillEditorGenerate.New(data.Catalog, type == 0 ? typeof(SingleTargetSkill) : type == 1 ? typeof(RangedSkill) : typeof(BuffSkill));
            ReleasePreview(); Discard(); data = next;
            data.AssetName = data.Draft.Id == 5 ? SkillDefinition.AnimationState(5) : "Skill" + data.Draft.Id;
            time = 0; playing = false; feedback = null;
        }
        void Load()
        {
            if (selected == null) return;
            var next = SkillEditorGenerate.Load(data.Catalog, selected);
            ReleasePreview(); Discard(); data = next;
            time = 0; playing = false;
            feedback = null;
        }

        void OnGUI()
        {
            using (new EditorGUI.DisabledScope(busy || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
            {
                data.Catalog = (GameplayCatalog)EditorGUILayout.ObjectField("GameplayCatalog", data.Catalog, typeof(GameplayCatalog), false);
                using (new EditorGUILayout.HorizontalScope())
                {
                    type = EditorGUILayout.Popup("새 스킬 종류", type, new[] { "Single — 락온 공격", "Ranged — RO 생성", "Buff — 스탯 버프" });
                    if (GUILayout.Button("+ 스킬 추가", GUILayout.Width(110))) Run(New);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    selected = (SkillDefinition)EditorGUILayout.ObjectField("기존 SO", selected, typeof(SkillDefinition), false);
                    using (new EditorGUI.DisabledScope(selected == null)) if (GUILayout.Button("불러오기", GUILayout.Width(110))) Run(Load);
                }
                if (data.Draft == null) { EditorGUILayout.HelpBox("종류를 선택하고 스킬을 추가하세요. Generate 전까지 원본 에셋과 서버 파일은 수정하지 않습니다.", MessageType.Info); return; }
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (var view = new EditorGUILayout.ScrollViewScope(scroll, GUILayout.Width(Mathf.Clamp(position.width * .44f, 340, 520))))
                    { scroll = view.scrollPosition; DrawFields(); }
                    using (new EditorGUILayout.VerticalScope()) DrawPreview();
                }
            }
            if (!string.IsNullOrEmpty(feedback)) EditorGUILayout.HelpBox(feedback, feedbackType);
            if (busy || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                EditorGUILayout.HelpBox(busy ? "요청을 처리 중입니다." : "편집 모드에서 컴파일이 끝난 뒤 수정할 수 있습니다.", MessageType.Info);
        }

        void DrawFields()
        {
            var s = data.Draft;
            EditorGUILayout.LabelField(s.GetType().Name, EditorStyles.boldLabel);
            s.Icon = (Sprite)EditorGUILayout.ObjectField("스킬 아이콘", s.Icon, typeof(Sprite), false);
            using (new EditorGUI.DisabledScope(data.Source != null))
            { data.AssetName = EditorGUILayout.TextField("SO 이름", data.AssetName); s.Id = EditorGUILayout.IntField("서버 ID", s.Id); }
            if (data.Source != null) EditorGUILayout.HelpBox("등록된 스킬은 이름·ID만 고정됩니다. 아래 수치는 수정 후 Generate로 반영하세요.", MessageType.None);
            var clip = (AnimationClip)EditorGUILayout.ObjectField("애니메이션", s.Animation, typeof(AnimationClip), false);
            if (clip != s.Animation)
            {
                s.Animation = clip;
                if (clip != null) ResizeDuration(clip.length);
            }
            var buff = s as BuffSkill;
            float duration = EditorGUILayout.FloatField(buff != null ? "시전 시간(초)" : "공격 시간(초)", s.AttackDuration);
            if (duration != s.AttackDuration && duration > 0 && EntityContentFile.Finite(duration)) ResizeDuration(duration);
            if (s.Animation != null) EditorGUILayout.LabelField("재생 속도", (s.Animation.length / Mathf.Max(.001f, s.AttackDuration)).ToString("0.###") + " 배속");
            float cooldown = EditorGUILayout.FloatField("기본 쿨타임", s.Cooldown);
            if (buff != null && cooldown != s.Cooldown)
                for (int i = 0; i < data.Cooldowns.Length; ++i)
                    if (data.Cooldowns[i] == s.Cooldown) data.Cooldowns[i] = cooldown;
            s.Cooldown = cooldown;
            if (buff != null)
            {
                buff.BuffTime = EditorGUILayout.FloatField("버프 발동 시각(초)", buff.BuffTime);
                buff.BuffDuration = EditorGUILayout.FloatField("버프 지속 시간(초)", buff.BuffDuration);
                buff.AttackBonus = EditorGUILayout.FloatField("공격력 증가량", buff.AttackBonus);
                buff.DefenceBonus = EditorGUILayout.FloatField("방어력 증가량", buff.DefenceBonus);
                buff.MoveSpeedBonus = EditorGUILayout.FloatField("이동 속도 증가량", buff.MoveSpeedBonus);
                DrawCastEffect(buff, true);
            }
            else
                DrawAttackFields(s);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("서버 랭크별 배율 / 쿨타임", EditorStyles.boldLabel);
            for (int i = 0; i < 5; ++i)
                using (new EditorGUILayout.HorizontalScope())
                { EditorGUILayout.LabelField("랭크 " + (i + 1), GUILayout.Width(52)); data.Multipliers[i] = EditorGUILayout.FloatField(data.Multipliers[i]); data.Cooldowns[i] = EditorGUILayout.FloatField(data.Cooldowns[i]); }
            if (buff != null)
                EditorGUILayout.HelpBox("랭크 배율은 모든 증가량에 적용됩니다. 습득한 스킬의 실제 쿨타임은 현재 랭크의 값을 사용합니다.", MessageType.None);
            EditorGUILayout.LabelField("SO 출력", data.Path, EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button("오류 검사")) Run(() => { SkillEditorGenerate.Validate(data); feedback = "입력과 연결 검사 통과."; feedbackType = MessageType.Info; });
            if (GUILayout.Button("Generate — 저장 및 콘텐츠 빌드", GUILayout.Height(30))) Run(Generate);
        }

        void DrawCastEffect(SkillDefinition s, bool buff)
        {
            s.CastEffect = (GameObject)EditorGUILayout.ObjectField("시전 파티클", s.CastEffect, typeof(GameObject), false);
            if (!buff) s.CastEffectTime = EditorGUILayout.FloatField("시전 파티클 시각", s.CastEffectTime);
            s.CastEffectOffset = EditorGUILayout.Vector3Field("시전 파티클 오프셋 XYZ", s.CastEffectOffset);
            s.CastEffectRotation = EditorGUILayout.Vector3Field("시전 파티클 회전 XYZ", s.CastEffectRotation);
            s.CastEffectScale = EditorGUILayout.Vector3Field("시전 파티클 스케일 XYZ", s.CastEffectScale);
            if (buff) EditorGUILayout.LabelField("재생 방식", "버프 지속 시간 동안 반복");
        }

        void DrawAttackFields(SkillDefinition s)
        {
            s.Reach = EditorGUILayout.FloatField("사거리", s.Reach);
            s.Damage = EditorGUILayout.FloatField("타격당 기본 대미지", s.Damage);
            s.AnimationSlot = EditorGUILayout.Popup("Animator 슬롯", Mathf.Clamp(s.AnimationSlot - 1, 0, 4),
                Enumerable.Range(1, 5).Select(SkillDefinition.AnimationState).ToArray()) + 1;
            EditorGUILayout.LabelField("공격 타이밍(초)", EditorStyles.boldLabel);
            var times = s.AttackTimes ?? Array.Empty<float>();
            for (int i = 0; i < times.Length; ++i)
            {
                int index = i;
                using (new EditorGUILayout.HorizontalScope())
                {
                    times[i] = EditorGUILayout.FloatField((i + 1).ToString(), times[i]);
                    if (GUILayout.Button("현재", GUILayout.Width(45))) times[i] = time;
                    if (GUILayout.Button("−", GUILayout.Width(25))) Run(() => s.AttackTimes = s.AttackTimes.Where((_, n) => n != index).ToArray());
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ 현재 시각 추가")) Run(() => s.AttackTimes = times.Concat(new[] { time }).ToArray());
                if (GUILayout.Button("시각 정렬")) Run(() => Array.Sort(s.AttackTimes));
            }
            DrawCastEffect(s, false);
            s.SwingEffect = (GameObject)EditorGUILayout.ObjectField("스킬 파티클", s.SwingEffect, typeof(GameObject), false);
            s.SwingOrigin = (SkillEffectOrigin)EditorGUILayout.EnumPopup("스킬 파티클 기준", s.SwingOrigin);
            s.EffectDelay = EditorGUILayout.FloatField("스킬 파티클 시각", s.EffectDelay);
            s.SwingEffectOffset = EditorGUILayout.Vector3Field("스킬 파티클 오프셋 XYZ", s.SwingEffectOffset);
            s.SwingEffectRotation = EditorGUILayout.Vector3Field("스킬 파티클 회전 XYZ", s.SwingEffectRotation);
            s.SwingEffectScale = EditorGUILayout.Vector3Field("스킬 파티클 스케일 XYZ", s.SwingEffectScale);
            if (s is RangedSkill ranged) DrawRanged(ranged);
            if (s.UsesRO && !(s is RangedSkill))
            {
                s.RangeDetector = (SkillRangeDetector)EditorGUILayout.ObjectField("기존 탐지 프리팹", s.RangeDetector, typeof(SkillRangeDetector), false);
                data.LegacyAreaRadius = EditorGUILayout.FloatField("기존 서버 범위", data.LegacyAreaRadius);
            }
            data.Knockback = EditorGUILayout.FloatField("넉백 거리", data.Knockback);
            data.DamageRatio = EditorGUILayout.FloatField("공격력 배율(-1: 고정 피해)", data.DamageRatio);
            EditorGUILayout.HelpBox("대미지는 타격당 기본값 × 랭크 배율에 서버 방어력을 적용합니다. 기존 스킬의 공격력 계산은 유지됩니다. 새 스킬의 습득/단축키 지정은 기존 진행 시스템을 따릅니다.", MessageType.None);
        }

        void DrawRanged(RangedSkill r)
        {
            EditorGUILayout.Space(); EditorGUILayout.LabelField("RO 생성과 탐지", EditorStyles.boldLabel);
            r.SpawnPoint = EditorGUILayout.Popup("RO 생성 기준", r.SpawnPoint == ROSpawnPoint.Caster ? 1 : 0, new[] { "몬스터 기준", "플레이어 기준" }) == 0 ? ROSpawnPoint.Target : ROSpawnPoint.Caster;
            r.RequiresTarget = r.NeedsTarget;
            r.Offset = EditorGUILayout.Vector3Field("RO 검사 기준 오프셋", r.Offset);
            r.SpawnTime = EditorGUILayout.FloatField("RO 생성 시각", r.SpawnTime);
            r.ServerRadius = EditorGUILayout.FloatField("서버 검증 반경(주황색)", r.ServerRadius);
            DrawShapes(r);
            if (GUILayout.Button("배치한 검사 범위로 서버 반경 맞춤")) FitRadius(r);
            EditorGUILayout.HelpBox("OverlapSphere의 XYZ 중심 좌표와 반경을 직접 입력하세요. 여러 구를 하나의 RO 검사 컴포넌트로 저장하며, 겹친 대상은 한 번만 반환합니다.", MessageType.None);
        }
        void DrawShapes(RangedSkill r)
        {
            EditorGUILayout.LabelField("RO 검사 범위 · OverlapSphere", EditorStyles.boldLabel);
            if (GUILayout.Button("+ OverlapSphere 추가"))
                Run(() => AddShape(new SkillRangeDetector.Shape { Radius = .5f }));
            var shapes = r.DetectionShapes ?? Array.Empty<SkillRangeDetector.Shape>();
            for (int i = 0; i < shapes.Length; ++i)
            {
                int index = i;
                var shape = shapes[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField((i + 1) + " · " + "OverlapSphere", EditorStyles.boldLabel);
                        if (GUILayout.Button("복제", GUILayout.Width(44))) Run(() => AddShape(r.DetectionShapes[index]));
                        if (GUILayout.Button("삭제", GUILayout.Width(44))) Run(() => { Undo.RecordObject(r, "검사 범위 삭제"); r.DetectionShapes = r.DetectionShapes.Where((_, n) => n != index).ToArray(); });
                    }
                    EditorGUI.BeginChangeCheck();
                    shape.Origin = EditorGUILayout.Vector3Field("중심 좌표 (RO 기준 XYZ)", shape.Origin);
                    shape.Radius = EditorGUILayout.FloatField("반경", shape.Radius);
                    if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(r, "검사 구 수정"); r.DetectionShapes[index] = shape; EditorUtility.SetDirty(r); }
                }
            }
        }
        void AddShape(SkillRangeDetector.Shape shape)
        {
            if (!(data.Draft is RangedSkill ranged)) return;
            Undo.RecordObject(ranged, "검사 구 추가");
            ranged.DetectionShapes = (ranged.DetectionShapes ?? Array.Empty<SkillRangeDetector.Shape>()).Append(shape).ToArray();
            EditorUtility.SetDirty(ranged);
        }
        static void FitRadius(RangedSkill ranged)
        {
            float extent = .01f;
            foreach (var shape in ranged.DetectionShapes ?? Array.Empty<SkillRangeDetector.Shape>())
            {
                extent = Mathf.Max(extent, shape.Origin.magnitude + shape.Radius);
            }
            Undo.RecordObject(ranged, "서버 검증 반경 맞춤"); ranged.ServerRadius = extent; EditorUtility.SetDirty(ranged);
        }
        void ResizeDuration(float duration)
        {
            var s = data.Draft; float factor = duration / Mathf.Max(.001f, s.AttackDuration);
            if (s is BuffSkill buff) buff.BuffTime *= factor;
            else if (s.AttackTimes != null) for (int i = 0; i < s.AttackTimes.Length; ++i) s.AttackTimes[i] *= factor;
            s.CastEffectTime *= factor; s.EffectDelay *= factor;
            if (s is RangedSkill r) r.SpawnTime *= factor;
            time *= factor; s.AttackDuration = duration;
        }
        void DrawPreview()
        {
            var buff = data.Draft as BuffSkill;
            float previewDuration = Mathf.Max(.001f, PreviewDuration);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(playing ? "멈춤" : "재생")) { if (time >= previewDuration) time = 0; playing = !playing; }
                if (GUILayout.Button("처음")) { time = 0; playing = false; }
                speed = EditorGUILayout.Slider("미리보기 속도", speed, .05f, 1);
            }
            time = EditorGUILayout.Slider("시간(초)", time, 0, previewDuration);
            Rect timeline = GUILayoutUtility.GetRect(10, 22, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(timeline, new Color(.14f, .14f, .14f));
            if (buff != null)
            {
                float begin = Mathf.Clamp01(buff.BuffTime / previewDuration);
                float end = Mathf.Clamp01((buff.BuffTime + buff.BuffDuration) / previewDuration);
                EditorGUI.DrawRect(new Rect(timeline.x + begin * timeline.width, timeline.y, Mathf.Max(0, end - begin) * timeline.width, timeline.height), new Color(.2f, .55f, .33f));
            }
            else foreach (float t in data.Draft.AttackTimes ?? Array.Empty<float>())
            {
                float x = timeline.x + Mathf.Clamp01(t / previewDuration) * timeline.width;
                EditorGUI.DrawRect(new Rect(x, timeline.y, 2, timeline.height), Color.red);
            }
            float cursor = timeline.x + time / previewDuration * timeline.width;
            EditorGUI.DrawRect(new Rect(cursor, timeline.y, 2, timeline.height), Color.white);
            EditorGUILayout.LabelField(buff != null ? "초록 구간은 버프 적용 시간" : "빨강: 타격 시점 / 흰색: 현재 시각", EditorStyles.miniLabel);
            if (buff == null) previewTarget = new Vector3(0, .75f, EditorGUILayout.FloatField("미리보기 대상 Z", previewTarget.z));
            Rect rect = GUILayoutUtility.GetRect(100, 300, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (!string.IsNullOrEmpty(previewError))
            {
                EditorGUI.HelpBox(rect, "미리보기 오류: " + previewError + "\n수치는 계속 편집할 수 있습니다.", MessageType.Warning);
                if (GUILayout.Button("미리보기 다시 시작")) ReleasePreview();
                return;
            }
            try
            {
                if (preview == null) preview = new SkillPreview();
                preview.TargetPosition = previewTarget;
                preview.Evaluate(data.Draft, time);
                preview.Draw(rect, data.Draft);

            }
            catch (Exception e) when (!(e is ExitGUIException))
            { preview?.Dispose(); preview = null; playing = false; previewError = e.GetType().Name + ": " + e.Message; }
        }
        void Generate()
        {
            busy = true; playing = false; ReleasePreview();
            try
            {
                string path = SkillEditorGenerate.Generate(data);
                string buildError = null;
                try { EntityEditorGenerate.BuildContent(); }
                catch (Exception e) { buildError = e.Message; }
                selected = AssetDatabase.LoadAssetAtPath<SkillDefinition>(path); Load();
                feedback = buildError == null
                    ? "스킬 저장·등록·Addressables 빌드 완료."
                    : "스킬은 저장됐지만 Addressables 빌드에 실패했습니다. Tools > EverWind > Rebuild Addressables에서 다시 빌드할 수 있습니다.\n" + buildError;
                feedbackType = buildError == null ? MessageType.Info : MessageType.Error;
                EditorGUIUtility.PingObject(selected);
            }
            finally { busy = false; }
        }
    }
}
