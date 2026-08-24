#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    // Wardrobe editor entry point. This marker also forces Unity to import the installed editor package.
    public sealed class WardrobeStudioWindow : EditorWindow
    {
        enum StudioTab { Wardrobe, Chimera }
        StudioTab activeTab;
        ChimeraStudioWindow embeddedChimera;
        GameObject characterPrefab;
        WardrobeController sceneCharacter;
        WardrobeCatalog catalog;
        GameObject dismantlePrefab;
        string[] dismantlePaths=Array.Empty<string>();
        readonly Dictionary<WardrobeSlot, WardrobeItem> selected = new();
        readonly Dictionary<WardrobeSlot, GameObject> directPrefabs = new();
        readonly Dictionary<WardrobeSlot, WardrobeItem> transientItems = new();
        readonly Dictionary<WardrobeSlot, int> variants = new();
        PreviewRenderUtility preview;
        GameObject previewCharacter;
        WardrobeController previewController;
        Vector2 leftScroll;
        Vector2 orbit = new Vector2(-20f, 8f);
        float distance = 3f;
        float heightOffset = 1f;
        Vector3 viewCenter;
        float fittedDistance = 3f;
        Color background = new Color(0.055f, 0.06f, 0.07f, 1f);
        bool autoRotate;
        double lastTime;
        string status = "请选择带 WardrobeController 的角色预制体。";

        [MenuItem("Tools/Wasteland Wardrobe/换装工作台")]
        public static void Open() => GetWindow<WardrobeStudioWindow>("换装工作台");
        public static void OpenChimeraTab()
        {
            var window=GetWindow<WardrobeStudioWindow>("换装工作台");
            window.activeTab=StudioTab.Chimera;window.Repaint();
        }

        void OnEnable()
        {
            minSize = new Vector2(920, 580);
            CreatePreview();
            lastTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            embeddedChimera=CreateInstance<ChimeraStudioWindow>();
            embeddedChimera.hideFlags=HideFlags.HideAndDontSave;
            embeddedChimera.InitializeEmbedded();
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            DestroyPreviewCharacter();
            preview?.Cleanup();
            preview = null;
            if(embeddedChimera!=null){embeddedChimera.ShutdownEmbedded();DestroyImmediate(embeddedChimera);embeddedChimera=null;}
            foreach(var item in transientItems.Values)if(item!=null)DestroyImmediate(item);
            transientItems.Clear();
        }

        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (autoRotate && previewCharacter != null)
            {
                orbit.x += (float)(now - lastTime) * 22f;
                Repaint();
            }
            lastTime = now;
        }

        void OnGUI()
        {
            DrawMainTabs();
            if(activeTab==StudioTab.Chimera)
            {
                embeddedChimera?.DrawEmbedded(new Rect(0,28,position.width,position.height-28),()=>{activeTab=StudioTab.Wardrobe;Repaint();});
                return;
            }
            DrawToolbar();
            Rect content = new Rect(0, 24, position.width, position.height - 24);
            float leftWidth = Mathf.Clamp(position.width * .34f, 300, 410);
            GUILayout.BeginArea(new Rect(content.x, content.y, leftWidth, content.height), EditorStyles.helpBox);
            DrawControls();
            GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(leftWidth + 2, content.y, content.width - leftWidth - 2, content.height));
            DrawPreview(GUILayoutUtility.GetRect(10, 10000, 10, 10000));
            GUILayout.EndArea();
        }

        void DrawMainTabs()
        {
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar,GUILayout.Height(26)))
            {
                bool wardrobe=GUILayout.Toggle(activeTab==StudioTab.Wardrobe,"普通换装",EditorStyles.toolbarButton,GUILayout.Width(110));
                bool chimera=GUILayout.Toggle(activeTab==StudioTab.Chimera,"三段嵌合",EditorStyles.toolbarButton,GUILayout.Width(110));
                if(wardrobe&&activeTab!=StudioTab.Wardrobe)activeTab=StudioTab.Wardrobe;
                else if(chimera&&activeTab!=StudioTab.Chimera)activeTab=StudioTab.Chimera;
                GUILayout.FlexibleSpace();
                if(GUILayout.Button("运行全套自检",EditorStyles.toolbarButton,GUILayout.Width(100)))
                {
                    WardrobeAutomatedTest.RequestRun();
                    status="已启动普通换装、三段嵌合和动画稳定性自检。";
                }
                GUILayout.Label("Mixamo 单骨架换装工具",EditorStyles.miniLabel);
            }
        }

        void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Mixamo 单骨架换装工作台", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                autoRotate = GUILayout.Toggle(autoRotate, "自动旋转", EditorStyles.toolbarButton);
                if (GUILayout.Button("正面适配", EditorStyles.toolbarButton)) FitPreview();
            }
        }

        void DrawControls()
        {
            leftScroll = EditorGUILayout.BeginScrollView(leftScroll);
            EditorGUILayout.LabelField("角色", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            characterPrefab = (GameObject)EditorGUILayout.ObjectField("预览预制体", characterPrefab, typeof(GameObject), false);
            if (EditorGUI.EndChangeCheck()) RebuildPreview();
            sceneCharacter = (WardrobeController)EditorGUILayout.ObjectField("场景角色", sceneCharacter, typeof(WardrobeController), true);
            catalog = (WardrobeCatalog)EditorGUILayout.ObjectField("服装目录", catalog, typeof(WardrobeCatalog), false);
            EditorGUI.BeginChangeCheck();
            dismantlePrefab=(GameObject)EditorGUILayout.ObjectField("导入待拆对象",dismantlePrefab,typeof(GameObject),false);
            if(EditorGUI.EndChangeCheck())dismantlePaths=ChimeraBuildEngine.RendererPaths(dismantlePrefab);
            if(dismantlePrefab!=null)EditorGUILayout.HelpBox($"已识别 {dismantlePaths.Length} 个可拆蒙皮对象。请在对应槽位点击“从待拆对象选择”。",MessageType.Info);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("ID 槽位", EditorStyles.boldLabel);
            foreach (WardrobeSlot slot in Enum.GetValues(typeof(WardrobeSlot))) DrawSlot(slot);

            EditorGUILayout.Space(8);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("刷新预览", GUILayout.Height(28))) ApplyAllToPreview();
                if (GUILayout.Button("清空搭配", GUILayout.Height(28))) ClearOutfit();
            }
            GUI.enabled = sceneCharacter != null;
            if (GUILayout.Button("应用到场景角色", GUILayout.Height(32))) ApplyToScene();
            GUI.enabled = true;

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("观看设置", EditorStyles.boldLabel);
            background = EditorGUILayout.ColorField("背景", background);
            heightOffset = EditorGUILayout.Slider("观看高度", heightOffset, -1f, 3f);
            distance = EditorGUILayout.Slider("观看距离", distance, .5f, 8f);
            EditorGUILayout.HelpBox("左键拖动旋转，滚轮缩放，右键拖动调整观看高度。", MessageType.Info);
            EditorGUILayout.HelpBox(status, status.StartsWith("错误") ? MessageType.Error : MessageType.None);
            EditorGUILayout.EndScrollView();
        }

        void DrawSlot(WardrobeSlot slot)
        {
            selected.TryGetValue(slot, out var current);
            variants.TryGetValue(slot, out int variant);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(SlotName(slot), EditorStyles.boldLabel);
                directPrefabs.TryGetValue(slot,out var direct);
                EditorGUI.BeginChangeCheck();
                direct=(GameObject)EditorGUILayout.ObjectField("直接服装Prefab",direct,typeof(GameObject),false);
                if(EditorGUI.EndChangeCheck())
                {
                    directPrefabs[slot]=direct;
                    if(direct!=null){selected[slot]=GetTransientItem(slot,direct);variants[slot]=-1;}
                    else if(transientItems.TryGetValue(slot,out var old)&&selected.TryGetValue(slot,out var chosen)&&chosen==old)selected[slot]=null;
                    ApplySlotToPreview(slot);
                }
                EditorGUILayout.LabelField("或使用正式服装资产",EditorStyles.miniLabel);
                EditorGUI.BeginChangeCheck();
                var next = (WardrobeItem)EditorGUILayout.ObjectField(current, typeof(WardrobeItem), false);
                if (EditorGUI.EndChangeCheck())
                {
                    if (next != null && next.slot != slot) { status = $"错误：{next.name} 属于 {next.slot}，不能放入 {slot}。"; }
                    else { selected[slot] = next; variants[slot] = -1; ApplySlotToPreview(slot); }
                }
                if (next != null && next.materialVariants != null && next.materialVariants.Length > 0)
                {
                    string[] names = new string[next.materialVariants.Length + 1]; names[0] = "Prefab 默认材质";
                    for (int i = 0; i < next.materialVariants.Length; i++) names[i + 1] = next.materialVariants[i] != null ? next.materialVariants[i].name : $"空材质 {i}";
                    int choice = EditorGUILayout.Popup("材质变体", variant + 1, names) - 1;
                    if (choice != variant) { variants[slot] = choice; ApplySlotToPreview(slot); }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUI.enabled=dismantlePrefab!=null&&dismantlePaths.Length>0;
                    if(GUILayout.Button("从待拆对象选择"))ShowDismantleMenu(slot);
                    GUI.enabled = catalog != null;
                    if (GUILayout.Button("从目录选择")) ShowCatalogMenu(slot);
                    GUI.enabled = next != null;
                    if (GUILayout.Button("卸下")) { selected[slot] = null; ApplySlotToPreview(slot); }
                    GUI.enabled = true;
                }
            }
        }

        void ShowDismantleMenu(WardrobeSlot slot)
        {
            var menu=new GenericMenu();
            foreach(string path in dismantlePaths)
            {
                string captured=path;
                menu.AddItem(new GUIContent(path),false,()=>
                {
                    directPrefabs[slot]=dismantlePrefab;
                    selected[slot]=GetTransientItem(slot,dismantlePrefab,captured);
                    variants[slot]=-1;ApplySlotToPreview(slot);Repaint();
                });
            }
            menu.ShowAsContext();
        }

        WardrobeItem GetTransientItem(WardrobeSlot slot,GameObject prefab,string rendererPath=null)
        {
            if(transientItems.TryGetValue(slot,out var old)&&old!=null)DestroyImmediate(old);
            var item=CreateInstance<WardrobeItem>();item.hideFlags=HideFlags.HideAndDontSave;
            item.itemId=$"preview_{slot}_{prefab.name}";item.slot=slot;item.prefab=prefab;item.rendererPath=rendererPath;item.coveredBodyRegions=BodyRegion.None;
            transientItems[slot]=item;return item;
        }

        void ShowCatalogMenu(WardrobeSlot slot)
        {
            var menu = new GenericMenu(); int count = 0;
            if (catalog != null && catalog.items != null)
                foreach (var item in catalog.items)
                    if (item != null && item.slot == slot) { var captured = item; menu.AddItem(new GUIContent(item.itemId), false, () => { selected[slot] = captured; variants[slot] = -1; ApplySlotToPreview(slot); Repaint(); }); count++; }
            if (count == 0) menu.AddDisabledItem(new GUIContent("目录中没有该槽位服装"));
            menu.ShowAsContext();
        }

        void CreatePreview()
        {
            preview = new PreviewRenderUtility(true);
            preview.cameraFieldOfView = 30f;
            preview.lights[0].intensity = 1.25f; preview.lights[0].transform.rotation = Quaternion.Euler(35, 35, 0);
            preview.lights[1].intensity = .65f; preview.lights[1].transform.rotation = Quaternion.Euler(340, 210, 0);
            preview.ambientColor = new Color(.32f, .32f, .32f);
        }

        void RebuildPreview()
        {
            DestroyPreviewCharacter();
            if (characterPrefab == null) { status = "请选择带 WardrobeController 的角色预制体。"; return; }
            previewCharacter = (GameObject)PrefabUtility.InstantiatePrefab(characterPrefab);
            if (previewCharacter == null) previewCharacter = Instantiate(characterPrefab);
            previewCharacter.hideFlags = HideFlags.HideAndDontSave;
            AlignFront(previewCharacter);
            previewController = previewCharacter.GetComponentInChildren<WardrobeController>(true);
            try
            {
                if (previewController == null)
                {
                    Transform hips = FindMixamoHips(previewCharacter.transform);
                    if (hips == null) { status = "错误：角色中没有找到 Mixamo Hips。"; return; }
                    previewController = previewCharacter.AddComponent<WardrobeController>();
                    previewController.Configure(hips);
                    status = "已自动识别 Mixamo 骨架并建立临时预览控制器。";
                }
                else { previewController.EnsureInitialized(); status = "预览角色已加载。"; }
            }
            catch (Exception e) { status = "错误：" + e.Message; }
            preview.AddSingleGO(previewCharacter);
            FitPreview();
            ApplyAllToPreview();
        }

        void DestroyPreviewCharacter()
        {
            if (previewCharacter != null) DestroyImmediate(previewCharacter);
            previewCharacter = null; previewController = null;
        }

        void ApplySlotToPreview(WardrobeSlot slot)
        {
            if (previewController == null) return;
            selected.TryGetValue(slot, out var item); variants.TryGetValue(slot, out int variant);
            try
            {
                if (item == null) previewController.Unequip(slot);
                else if (!previewController.Equip(item, variant)) status = $"错误：{item.itemId} 绑定失败，请看 Console。";
                else status = $"已预览：{item.itemId}";
            }
            catch (Exception e) { status = "错误：" + e.Message; }
            ReattachPreviewScene();
            Repaint();
        }

        void ReattachPreviewScene()
        {
            if(previewCharacter==null)return;
            // Clothing is explicitly moved into previewCharacter.scene by WardrobeController.
            // Re-adding/cleaning PreviewRenderUtility can destroy or detach the existing preview object.
            EditorApplication.QueuePlayerLoopUpdate();
        }

        void ApplyAllToPreview() { foreach (WardrobeSlot slot in Enum.GetValues(typeof(WardrobeSlot))) ApplySlotToPreview(slot); }
        void ClearOutfit() { foreach (WardrobeSlot slot in Enum.GetValues(typeof(WardrobeSlot))) { selected[slot] = null; variants[slot] = -1; previewController?.Unequip(slot); } status = "搭配已清空。"; }
        void ApplyToScene()
        {
            Undo.RegisterFullObjectHierarchyUndo(sceneCharacter.gameObject, "应用换装搭配");
            try { sceneCharacter.EnsureInitialized(); foreach (WardrobeSlot slot in Enum.GetValues(typeof(WardrobeSlot))) { selected.TryGetValue(slot, out var item); variants.TryGetValue(slot, out int v); if (item == null) sceneCharacter.Unequip(slot); else sceneCharacter.Equip(item, v); } status = "已应用到场景角色。"; EditorUtility.SetDirty(sceneCharacter); }
            catch (Exception e) { status = "错误：" + e.Message; }
        }

        void DrawPreview(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                preview.BeginPreview(rect, GUIStyle.none);
                preview.camera.backgroundColor = background;
                preview.camera.clearFlags = CameraClearFlags.Color;
                Vector3 target = viewCenter + Vector3.up * heightOffset;
                Quaternion rot = Quaternion.Euler(orbit.y, orbit.x, 0);
                preview.camera.transform.position = target + rot * new Vector3(0, 0, -distance);
                preview.camera.transform.rotation = rot;
                preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 100f;
                preview.Render(true);
                preview.EndAndDrawPreview(rect);
            }
            HandlePreviewInput(rect);
        }

        void HandlePreviewInput(Rect rect)
        {
            var e = Event.current; if (!rect.Contains(e.mousePosition)) return;
            if (e.type == EventType.MouseDrag && e.button == 0) { orbit += e.delta * new Vector2(1f, -.7f); orbit.y = Mathf.Clamp(orbit.y, -80, 80); e.Use(); Repaint(); }
            else if (e.type == EventType.MouseDrag && e.button == 1) { heightOffset += e.delta.y * .01f; e.Use(); Repaint(); }
            else if (e.type == EventType.ScrollWheel) { distance = Mathf.Clamp(distance * (1f + e.delta.y * .06f), .5f, 8f); e.Use(); Repaint(); }
        }

        static string SlotName(WardrobeSlot slot) => slot switch { WardrobeSlot.Head => "头部", WardrobeSlot.Top => "上衣", WardrobeSlot.Pants => "裤子", WardrobeSlot.Shoes => "鞋", WardrobeSlot.Gloves => "手套", _ => slot.ToString() };

        static Transform FindMixamoHips(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (WardrobeController.NormalizeBoneName(t.name) == "hips") return t;
            return null;
        }

        static void AlignFront(GameObject value)
        {
            Vector3 front=ChimeraBuildEngine.DetectFront(value); front.y=0;
            if(front.sqrMagnitude>.001f) value.transform.rotation=Quaternion.FromToRotation(front.normalized,Vector3.back)*value.transform.rotation;
        }

        void FitPreview()
        {
            if(previewCharacter==null)return;AlignFront(previewCharacter);
            Bounds b=ChimeraBuildEngine.CalculateRenderBounds(previewCharacter);viewCenter=b.center;
            float radius=Mathf.Max(.01f,b.extents.magnitude);fittedDistance=radius/Mathf.Tan(15*Mathf.Deg2Rad)*1.12f;
            distance=fittedDistance;heightOffset=0;orbit=Vector2.zero;Repaint();
        }
    }
}
#endif
