#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wasteland.Wardrobe.Editor
{
    public sealed class ChimeraStudioWindow : EditorWindow
    {
        GameObject subject, source, previewObject;
        Avatar targetAvatar;
        readonly List<ChimeraPartSelection> choices=new();
        readonly Dictionary<CharacterPart,int> selected=new();
        readonly Dictionary<CharacterPart,Vector2> partScroll=new();
        PartThumbnailCache thumbnails;
        bool compactLists;
        bool seamWeld=true;
        bool combineToSingleMesh=true;
        bool autoLegacySeamIds;
        bool weldNeck=true,weldWaist=true;
        float seamMaximumDistance=.03f;
        readonly ChimeraRetargetMode mode=ChimeraRetargetMode.DirectBoneRedirect;
        PreviewRenderUtility preview;
        Vector2 orbit=new(0,0),scroll;float distance=3,height=1;Vector3 viewCenter;float fittedDistance=3;
        string outputName="ChimeraCharacter",status="导入主体和来源后，分别选择头部、上身和下身。";

        public static void Open()=>WardrobeStudioWindow.OpenChimeraTab();
        internal void InitializeEmbedded()
        {
            if(preview!=null)return;
            minSize=new Vector2(1100,680);thumbnails=new PartThumbnailCache();preview=new PreviewRenderUtility(true);preview.cameraFieldOfView=30;preview.lights[0].intensity=1.2f;preview.lights[0].transform.rotation=Quaternion.Euler(35,35,0);preview.lights[1].intensity=.6f;preview.ambientColor=Color.gray*.6f;
        }
        internal void ShutdownEmbedded(){ClearPreview();thumbnails?.Dispose();thumbnails=null;preview?.Cleanup();preview=null;}
        internal void DrawEmbedded(Rect area,Action showWardrobe)
        {
            InitializeEmbedded();
            GUILayout.BeginArea(area);
            DrawContent(showWardrobe,area.width,area.height);
            GUILayout.EndArea();
        }
        void OnEnable(){minSize=new Vector2(1100,680);thumbnails=new PartThumbnailCache();preview=new PreviewRenderUtility(true);preview.cameraFieldOfView=30;preview.lights[0].intensity=1.2f;preview.lights[0].transform.rotation=Quaternion.Euler(35,35,0);preview.lights[1].intensity=.6f;preview.ambientColor=Color.gray*.6f;}
        void OnDisable(){ClearPreview();thumbnails?.Dispose();preview?.Cleanup();}

        void OnGUI()
        {
            DrawContent(()=>{WardrobeStudioWindow.Open();Close();},position.width,position.height);
        }

        void DrawContent(Action showWardrobe,float contentWidth,float contentHeight)
        {
            const float left=520;
            GUILayout.BeginArea(new Rect(0,0,left,contentHeight),EditorStyles.helpBox);scroll=EditorGUILayout.BeginScrollView(scroll);
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar)){GUILayout.Label("三段嵌合",EditorStyles.boldLabel);GUILayout.FlexibleSpace();compactLists=GUILayout.Toggle(compactLists,"紧凑列表",EditorStyles.toolbarButton);if(GUILayout.Button("刷新缩略图",EditorStyles.toolbarButton)){thumbnails.Clear();Repaint();}if(GUILayout.Button("正面适配",EditorStyles.toolbarButton))FitPreview();}
            EditorGUI.BeginChangeCheck();subject=(GameObject)EditorGUILayout.ObjectField("主体预制体",subject,typeof(GameObject),false);source=(GameObject)EditorGUILayout.ObjectField("来源预制体",source,typeof(GameObject),false);if(EditorGUI.EndChangeCheck()){AutoPickAvatar();RefreshParts();}
            targetAvatar=(Avatar)EditorGUILayout.ObjectField("主体 Humanoid Avatar",targetAvatar,typeof(Avatar),false);
            if(targetAvatar==null||!targetAvatar.isHuman)EditorGUILayout.HelpBox("未设置有效 Humanoid Avatar：生成的蒙皮仍可绑定，但 Humanoid 动作不能保证播放。",MessageType.Warning);
            EditorGUILayout.LabelField("骨骼策略","直接骨骼映射（正式）");
            EditorGUILayout.HelpBox("保留来源服装的权重与 Bind Pose，并映射到主体的同名 Mixamo 骨骼。",MessageType.Info);
            seamWeld=EditorGUILayout.Toggle("合并接缝边缘",seamWeld);
            combineToSingleMesh=EditorGUILayout.Toggle("生成单一完整网格",combineToSingleMesh);
            autoLegacySeamIds=EditorGUILayout.Toggle("旧素材自动识别接缝",autoLegacySeamIds);
            weldNeck=EditorGUILayout.Toggle("焊接颈部接口",weldNeck);
            weldWaist=EditorGUILayout.Toggle("焊接腰部接口",weldWaist);
            using(new EditorGUI.DisabledScope(!seamWeld))
                seamMaximumDistance=EditorGUILayout.FloatField("最大允许错位（米）",Mathf.Max(.00001f,seamMaximumDistance));
            EditorGUILayout.HelpBox("使用 UV2 接缝 ID。颈部执行“中连上”，腰部执行“下连中”；同步位置、法线、切线与蒙皮权重。编号缺失或错位超限时停止生成。",MessageType.Info);
            EditorGUILayout.Space(6);
            DrawPartWindow(CharacterPart.Head,"上窗口：头部");
            DrawPartWindow(CharacterPart.UpperBody,"中窗口：上身");
            DrawPartWindow(CharacterPart.LowerBody,"下窗口：下身");
            GUI.enabled=subject!=null&&choices.Count>0;if(GUILayout.Button("生成/刷新完整预览",GUILayout.Height(36)))Build();GUI.enabled=previewObject!=null;
            outputName=EditorGUILayout.TextField("输出名称",outputName);
            GUI.enabled=previewObject!=null;
            if(GUILayout.Button("保存 Mesh 与 Prefab",GUILayout.Height(34)))Save();
            GUI.enabled=previewObject!=null;
            if(GUILayout.Button("清除预览"))ClearPreview();GUI.enabled=true;
            EditorGUILayout.HelpBox(status,status.StartsWith("错误")?MessageType.Error:MessageType.None);
            DrawUnknownList();
            EditorGUILayout.HelpBox("列表同时包含主体和来源部件。选择主体条目即可恢复原部件；不会覆盖原 FBX/Prefab。",MessageType.Info);
            EditorGUILayout.EndScrollView();GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(left+2,0,contentWidth-left-2,contentHeight));DrawPreview(GUILayoutUtility.GetRect(10,10000,10,10000));GUILayout.EndArea();
        }

        void RefreshParts()
        {
            thumbnails?.Clear();
            choices.Clear();choices.AddRange(ChimeraBuildEngine.CollectParts(subject));choices.AddRange(ChimeraBuildEngine.CollectParts(source));
            foreach(CharacterPart p in new[]{CharacterPart.Head,CharacterPart.UpperBody,CharacterPart.LowerBody})
            {
                var options=choices.Where(x=>x.part==p).ToList();int own=options.FindIndex(x=>x.prefab==subject);selected[p]=Mathf.Max(0,own);
            }
            int unknown=0;foreach(var p in new[]{subject,source})if(p!=null)foreach(var r in p.GetComponentsInChildren<SkinnedMeshRenderer>(true))if(ChimeraBuildEngine.Classify(r)==CharacterPart.Unknown)unknown++;
            status=$"已按名称后缀登记 {choices.Count} 个部件；未识别 {unknown} 个（请以 上/中/下 结尾命名）。";
        }

        void DrawPartWindow(CharacterPart part,string title)
        {
            var options=choices.Where(x=>x.part==part).ToList();
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(title,EditorStyles.boldLabel);
                if(options.Count==0){EditorGUILayout.HelpBox("未识别到该部位",MessageType.Warning);return;}
                string[] labels=options.Select(x=>x.displayName).ToArray();int index=selected.TryGetValue(part,out int v)?Mathf.Clamp(v,0,options.Count-1):0;
                if(compactLists)
                {
                    index=EditorGUILayout.Popup("当前选择",index,labels);selected[part]=index;
                    EditorGUILayout.LabelField("来源",options[index].prefab.name);EditorGUILayout.LabelField("Renderer",options[index].rendererPath,EditorStyles.miniLabel);
                    return;
                }
                Vector2 ps=partScroll.TryGetValue(part,out var stored)?stored:Vector2.zero;
                ps=EditorGUILayout.BeginScrollView(ps,false,true,GUILayout.Height(176));
                using(new EditorGUILayout.HorizontalScope())
                {
                    for(int i=0;i<options.Count;i++)DrawPartCard(part,options[i],i,index);
                }
                EditorGUILayout.EndScrollView();partScroll[part]=ps;
            }
        }

        void DrawPartCard(CharacterPart part,ChimeraPartSelection item,int index,int current)
        {
            bool active=index==current;
            GUIStyle box=new GUIStyle(EditorStyles.helpBox){fixedWidth=146,fixedHeight=156};
            Color old=GUI.backgroundColor;if(active)GUI.backgroundColor=new Color(.35f,.72f,1f);
            using(new EditorGUILayout.VerticalScope(box))
            {
                GUI.backgroundColor=old;
                Rect imageRect=GUILayoutUtility.GetRect(128,100,GUILayout.Width(128),GUILayout.Height(100));
                Texture2D tex=thumbnails.Get(item);
                if(tex!=null)GUI.DrawTexture(imageRect,tex,ScaleMode.ScaleToFit,false);
                else EditorGUI.DrawRect(imageRect,new Color(.12f,.12f,.12f));
                string origin=item.prefab==subject?"主体":"来源";
                GUILayout.Label($"[{origin}] {item.prefab.name}",EditorStyles.miniBoldLabel,GUILayout.Width(128));
                GUILayout.Label(item.rendererPath,EditorStyles.miniLabel,GUILayout.Width(128));
                if(GUI.Button(new Rect(imageRect.x,imageRect.y,128,142),GUIContent.none,GUIStyle.none)){selected[part]=index;status=$"已选择：{item.displayName}";Repaint();}
            }
            GUI.backgroundColor=old;
        }

        void DrawUnknownList()
        {
            var unknown=new List<string>();
            foreach(var p in new[]{subject,source})if(p!=null)foreach(var r in p.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(ChimeraBuildEngine.Classify(r)==CharacterPart.Unknown)unknown.Add($"{p.name} / {r.name}");
            if(unknown.Count==0)return;
            EditorGUILayout.Space(4);EditorGUILayout.LabelField("未识别对象（需要以 上/中/下 结尾）",EditorStyles.boldLabel);
            foreach(string value in unknown)EditorGUILayout.LabelField("• "+value,EditorStyles.miniLabel);
        }

        ChimeraPartSelection[] CurrentSelections()=>new[]{CharacterPart.Head,CharacterPart.UpperBody,CharacterPart.LowerBody}.Select(p=>{var a=choices.Where(x=>x.part==p).ToList();return a.Count==0?null:a[Mathf.Clamp(selected[p],0,a.Count-1)];}).Where(x=>x!=null).ToArray();
        void Build(){ClearPreview();try{var settings=new SeamWeldSettings{enabled=seamWeld,maximumSnapDistance=Mathf.Max(.00001f,seamMaximumDistance),autoGenerateLegacyIds=autoLegacySeamIds,weldNeck=weldNeck,weldWaist=weldWaist};previewObject=ChimeraBuildEngine.BuildComposite(subject,CurrentSelections(),mode,out status,settings,combineToSingleMesh);ApplyAvatar(previewObject);AlignFront(previewObject);preview.AddSingleGO(previewObject);FitPreview();Repaint();}catch(Exception e){status="错误："+e.Message;Debug.LogException(e);}}
        void Save(){try{string n=string.IsNullOrWhiteSpace(outputName)?"ChimeraCharacter":outputName.Trim();string p=ChimeraBuildEngine.SaveAssets(previewObject,"Assets/h换装系统/Generated",n);string check=ChimeraBuildEngine.ValidateAndRepairSavedPrefab(p);status="已保存："+p+"\n"+check;Selection.activeObject=AssetDatabase.LoadAssetAtPath<GameObject>(p);}catch(Exception e){status="错误："+e.Message;Debug.LogException(e);}}
        void ClearPreview(){if(previewObject!=null)DestroyImmediate(previewObject);previewObject=null;Repaint();}
        void AutoPickAvatar(){targetAvatar=ChimeraBuildEngine.FindHumanAvatar(subject);}
        void ApplyAvatar(GameObject value){if(value==null)return;var animator=value.GetComponentInChildren<Animator>(true);if(animator==null)animator=value.AddComponent<Animator>();if(targetAvatar!=null)animator.avatar=targetAvatar;}
        static void AlignFront(GameObject v){Vector3 f=ChimeraBuildEngine.DetectFront(v);f.y=0;if(f.sqrMagnitude>.001f)v.transform.rotation=Quaternion.FromToRotation(f.normalized,Vector3.back)*v.transform.rotation;}
        void FitPreview(){if(previewObject==null)return;AlignFront(previewObject);Bounds b=ChimeraBuildEngine.CalculateRenderBounds(previewObject);viewCenter=b.center;float radius=Mathf.Max(.01f,b.extents.magnitude);fittedDistance=radius/Mathf.Tan(15*Mathf.Deg2Rad)*1.12f;distance=fittedDistance;height=0;orbit=Vector2.zero;Repaint();}
        void DrawPreview(Rect r){if(Event.current.type==EventType.Repaint){preview.BeginPreview(r,GUIStyle.none);preview.camera.clearFlags=CameraClearFlags.Color;preview.camera.backgroundColor=new Color(.04f,.045f,.05f,1);Vector3 t=viewCenter+Vector3.up*height;Quaternion q=Quaternion.Euler(orbit.y,orbit.x,0);preview.camera.transform.position=t+q*new Vector3(0,0,-distance);preview.camera.transform.rotation=q;float radius=previewObject?ChimeraBuildEngine.CalculateRenderBounds(previewObject).extents.magnitude:1;preview.camera.nearClipPlane=Mathf.Max(.001f,distance-radius*1.5f);preview.camera.farClipPlane=Mathf.Max(100,distance+radius*3);preview.Render(true);preview.EndAndDrawPreview(r);}var e=Event.current;if(!r.Contains(e.mousePosition))return;if(e.type==EventType.MouseDrag&&e.button==0){orbit+=e.delta*new Vector2(1,-.7f);orbit.y=Mathf.Clamp(orbit.y,-80,80);e.Use();Repaint();}else if(e.type==EventType.MouseDrag&&e.button==1){height+=e.delta.y*Mathf.Max(.001f,fittedDistance)*.003f;e.Use();Repaint();}else if(e.type==EventType.ScrollWheel){distance=Mathf.Clamp(distance*(1+e.delta.y*.06f),fittedDistance*.15f,fittedDistance*6);e.Use();Repaint();}}
    }
}
#endif
