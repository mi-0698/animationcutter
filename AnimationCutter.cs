using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;

namespace MistukiScript.AnimationCutter
{
    public class AnimationCutter : EditorWindow
    {
        [MenuItem("Tools/Mitsuki/Animation Cutter(アニメーション分割)")]
        public static void ShowWindow()
        {
            var window = GetWindow<AnimationCutter>("Animation Cutter");
            window.minSize = new Vector2(600, 500);
        }

        private AnimationClip sourceClip;
        private AnimationClip prevSourceClip;

        [System.Serializable]
        public class SplitSegment
        {
            public bool export = true;
            public string clipName = "NewClip";
        }

        [SerializeField] private List<float> splitFrames = new List<float>();
        [SerializeField] private List<SplitSegment> segments = new List<SplitSegment>() { new SplitSegment() };

        private Vector2 scrollPos;
        private int draggingMarkerIndex = -1;

        private List<float> cachedKeyframes = new List<float>();

        private void OnGUI()
        {
            GUILayout.Label("アニメーション 分割ツール", EditorStyles.largeLabel);
            EditorGUILayout.Space();

            sourceClip = (AnimationClip)EditorGUILayout.ObjectField("元のアニメーション (Source)", sourceClip, typeof(AnimationClip), false);
            
            if (sourceClip != prevSourceClip)
            {
                OnSourceClipChanged();
                prevSourceClip = sourceClip;
            }

            if (sourceClip == null)
            {
                EditorGUILayout.HelpBox("分割したいAnimationClipを設定してください。", MessageType.Warning);
                return;
            }

            float totalFrames = sourceClip.length * sourceClip.frameRate;

            EditorGUILayout.HelpBox($"長さ: {sourceClip.length:F2}秒 / フレームレート: {sourceClip.frameRate}fps\n総フレーム数: {Mathf.RoundToInt(totalFrames)}", MessageType.Info);
            EditorGUILayout.Space();

            GUILayout.Label("◆ 分割バー (Timeline)", EditorStyles.boldLabel);
            GUILayout.Label("・タイムライン上部（定規部分）を左クリックで分割バーを追加\n・赤い分割バーの頭をドラッグで移動\n・分割バーを右クリックで削除（メニュー表示）", EditorStyles.helpBox);

            DrawTimeline(totalFrames);

            EditorGUILayout.Space();
            GUILayout.Label("◆ 分割リスト (Segments)", EditorStyles.boldLabel);

            scrollPos = EditorGUILayout.BeginScrollView(scrollPos, "box");

            for (int i = 0; i < segments.Count; i++)
            {
                float startFrame = i == 0 ? 0 : splitFrames[i - 1];
                float endFrame = i == segments.Count - 1 ? Mathf.Round(totalFrames) : splitFrames[i];

                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                
                EditorGUILayout.BeginHorizontal();
                segments[i].export = EditorGUILayout.ToggleLeft($"セグメント {i + 1}  [{startFrame} 〜 {endFrame} フレーム]", segments[i].export, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                
                if (i < segments.Count - 1)
                {
                    if (GUILayout.Button("✖ 分割バーを削除して統合", EditorStyles.miniButton))
                    {
                        RemoveSplitFrame(i);
                        GUIUtility.ExitGUI();
                    }
                }

                EditorGUILayout.EndHorizontal();

                if (segments[i].export)
                {
                    segments[i].clipName = EditorGUILayout.TextField("出力名", segments[i].clipName);
                }
                else
                {
                    EditorGUILayout.LabelField("※この区間は保存されません (Skip)", EditorStyles.centeredGreyMiniLabel);
                }

                EditorGUILayout.EndVertical();
                EditorGUILayout.Space();
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.Space();

            bool canExport = false;
            foreach (var seg in segments) if (seg.export) canExport = true;

            GUI.enabled = canExport;
            GUI.backgroundColor = new Color(0.7f, 1f, 0.7f);
            if (GUILayout.Button("指定したセグメントを保存\n(Save Selected Segments)", GUILayout.Height(40)))
            {
                ExecuteCut();
            }
            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
        }

        private void OnSourceClipChanged()
        {
            splitFrames.Clear();
            segments.Clear();
            cachedKeyframes.Clear();

            if (sourceClip != null)
            {
                var seg = new SplitSegment();
                seg.clipName = sourceClip.name + "_Cut1";
                segments.Add(seg);
                CacheKeyframes();
            }
            else
            {
                segments.Add(new SplitSegment());
            }
        }

        private void CacheKeyframes()
        {
            if (sourceClip == null) return;
            
            HashSet<float> keyTimes = new HashSet<float>();
            
            EditorCurveBinding[] curveBindings = AnimationUtility.GetCurveBindings(sourceClip);
            foreach (var binding in curveBindings)
            {
                AnimationCurve curve = AnimationUtility.GetEditorCurve(sourceClip, binding);
                foreach (var key in curve.keys) keyTimes.Add(key.time);
            }
            
            EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(sourceClip);
            foreach (var binding in objBindings)
            {
                ObjectReferenceKeyframe[] keys = AnimationUtility.GetObjectReferenceCurve(sourceClip, binding);
                foreach (var key in keys) keyTimes.Add(key.time);
            }

            AnimationEvent[] events = AnimationUtility.GetAnimationEvents(sourceClip);
            foreach (var ev in events) keyTimes.Add(ev.time);
            
            float fps = sourceClip.frameRate;
            HashSet<float> frameSet = new HashSet<float>();
            foreach(float t in keyTimes)
            {
                frameSet.Add(Mathf.Round(t * fps));
            }

            cachedKeyframes.AddRange(frameSet);
            cachedKeyframes.Sort();
        }

        private void DrawTimeline(float totalFrames)
        {
            float headerHeight = 22f;
            float bodyHeight = 100f; // Taller like a real animation tab
            float totalHeight = headerHeight + bodyHeight;

            Rect fullRect = GUILayoutUtility.GetRect(GUIContent.none, EditorStyles.helpBox, GUILayout.Height(totalHeight), GUILayout.ExpandWidth(true));

            if (totalFrames <= 0) return;

            // Background calculation
            Rect headerRect = new Rect(fullRect.x, fullRect.y, fullRect.width, headerHeight);
            Rect bodyRect = new Rect(fullRect.x, fullRect.y + headerHeight, fullRect.width, bodyHeight);

            // Left padding to keep labels from hitting edge
            float padX = 10f;
            float usableWidth = fullRect.width - (padX * 2);
            float startX = fullRect.x + padX;

            EditorGUI.DrawRect(headerRect, new Color(0.25f, 0.25f, 0.25f));
            EditorGUI.DrawRect(bodyRect, new Color(0.18f, 0.18f, 0.18f));

            float pixelsPerFrame = usableWidth / Mathf.Max(1, totalFrames);
            
            // Grid and Ticks
            int step = 1;
            if (pixelsPerFrame < 25f) step = 5;
            if (pixelsPerFrame < 10f) step = 10;
            if (pixelsPerFrame < 2.5f) step = 50;
            if (pixelsPerFrame < 0.5f) step = 100;

            GUIStyle tickTextStyle = new GUIStyle(EditorStyles.miniLabel);
            tickTextStyle.normal.textColor = new Color(0.7f, 0.7f, 0.7f);
            tickTextStyle.alignment = TextAnchor.LowerCenter;

            for (int f = 0; f <= totalFrames; f += step)
            {
                float x = startX + (f / totalFrames) * usableWidth;

                // Ruler tick
                EditorGUI.DrawRect(new Rect(x, headerRect.y + headerRect.height - 5, 1, 5), new Color(0.6f, 0.6f, 0.6f));
                
                // Tick Label
                GUI.Label(new Rect(x - 20, headerRect.y, 40, headerRect.height - 5), f.ToString(), tickTextStyle);

                // Body vertical grid line
                EditorGUI.DrawRect(new Rect(x, bodyRect.y, 1, bodyRect.height), new Color(0.3f, 0.3f, 0.3f, 0.4f));
            }

            // Draw Segments Backing
            for (int i = 0; i <= splitFrames.Count; i++)
            {
                float sf = i == 0 ? 0 : splitFrames[i - 1];
                float ef = i == splitFrames.Count ? totalFrames : splitFrames[i];

                float sx = startX + (sf / totalFrames) * usableWidth;
                float ex = startX + (ef / totalFrames) * usableWidth;

                Rect segRect = new Rect(sx, bodyRect.y, ex - sx, bodyRect.height);

                Color segColor = i % 2 == 0 ? new Color(0.2f, 0.45f, 0.7f, 0.2f) : new Color(0.15f, 0.35f, 0.55f, 0.2f);
                if (segments.Count > i && !segments[i].export)
                {
                    segColor = new Color(0.1f, 0.1f, 0.1f, 0.5f);
                }

                EditorGUI.DrawRect(segRect, segColor);

                // Label in center
                if (ex - sx > 60)
                {
                    GUIStyle segLblStyle = new GUIStyle(EditorStyles.boldLabel);
                    segLblStyle.alignment = TextAnchor.MiddleCenter;
                    segLblStyle.normal.textColor = new Color(1f, 1f, 1f, 0.4f);
                    string name = segments.Count > i ? segments[i].clipName : $"Seg {i+1}";
                    GUI.Label(segRect, name, segLblStyle);
                }
            }

            // Draw Keyframes (Diamonds)
            Handles.color = new Color(0.8f, 0.8f, 0.8f, 0.8f);
            float keyframeY = bodyRect.y + 12f; // Top row inside body

            foreach (float kf in cachedKeyframes)
            {
                float x = startX + (kf / totalFrames) * usableWidth;
                
                // Draw Diamond
                Vector3[] diamond = new Vector3[] {
                    new Vector3(x, keyframeY - 4),
                    new Vector3(x + 4, keyframeY),
                    new Vector3(x, keyframeY + 4),
                    new Vector3(x - 4, keyframeY)
                };
                Handles.DrawAAConvexPolygon(diamond);
            }

            Event e = Event.current;

            // Draw Split Markers (Red playheads)
            for (int i = 0; i < splitFrames.Count; i++)
            {
                float x = startX + (splitFrames[i] / totalFrames) * usableWidth;
                
                // Vertical Line spanning whole timeline
                EditorGUI.DrawRect(new Rect(x, headerRect.y, 1, fullRect.height), Color.red);

                // Playhead top
                Handles.color = Color.red;
                Vector3[] head = new Vector3[] {
                    new Vector3(x - 6, headerRect.y),
                    new Vector3(x + 6, headerRect.y),
                    new Vector3(x + 6, headerRect.y + 10),
                    new Vector3(x, headerRect.y + 18),
                    new Vector3(x - 6, headerRect.y + 10)
                };
                Handles.DrawAAConvexPolygon(head);

                // Interaction rect
                Rect markerRect = new Rect(x - 8, fullRect.y, 16, fullRect.height);
                EditorGUIUtility.AddCursorRect(markerRect, MouseCursor.ResizeHorizontal);
            }

            int controlID = GUIUtility.GetControlID(FocusType.Passive);

            switch (e.GetTypeForControl(controlID))
            {
                case EventType.MouseDown:
                    if (fullRect.Contains(e.mousePosition))
                    {
                        if (e.button == 0) // Left click
                        {
                            bool clickedMarker = false;
                            for (int i = 0; i < splitFrames.Count; i++)
                            {
                                float x = startX + (splitFrames[i] / totalFrames) * usableWidth;
                                if (Mathf.Abs(e.mousePosition.x - x) < 8f)
                                {
                                    draggingMarkerIndex = i;
                                    clickedMarker = true;
                                    GUIUtility.hotControl = controlID;
                                    e.Use();
                                    break;
                                }
                            }

                            if (!clickedMarker)
                            {
                                // Only add if clicking on header or grid
                                float frame = Mathf.Round(((e.mousePosition.x - startX) / usableWidth) * totalFrames);
                                frame = Mathf.Clamp(frame, 1, totalFrames - 1);
                                AddSplitFrame(frame);
                                GUIUtility.hotControl = controlID;
                                draggingMarkerIndex = splitFrames.IndexOf(frame);
                                e.Use();
                            }
                        }
                        else if (e.button == 1) // Right click
                        {
                            for (int i = 0; i < splitFrames.Count; i++)
                            {
                                float x = startX + (splitFrames[i] / totalFrames) * usableWidth;
                                if (Mathf.Abs(e.mousePosition.x - x) < 8f)
                                {
                                    int indexToRemove = i;
                                    GenericMenu menu = new GenericMenu();
                                    menu.AddItem(new GUIContent("この分割バーを削除"), false, () => {
                                        RemoveSplitFrame(indexToRemove);
                                    });
                                    menu.ShowAsContext();
                                    e.Use();
                                    break;
                                }
                            }
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlID && draggingMarkerIndex != -1)
                    {
                        float frame = Mathf.Round(((e.mousePosition.x - startX) / usableWidth) * totalFrames);
                        
                        float minFrame = draggingMarkerIndex == 0 ? 1 : splitFrames[draggingMarkerIndex - 1] + 1;
                        float maxFrame = draggingMarkerIndex == splitFrames.Count - 1 ? totalFrames - 1 : splitFrames[draggingMarkerIndex + 1] - 1;

                        frame = Mathf.Clamp(frame, minFrame, maxFrame);
                        splitFrames[draggingMarkerIndex] = frame;

                        Repaint();
                        e.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlID)
                    {
                        GUIUtility.hotControl = 0;
                        draggingMarkerIndex = -1;
                        e.Use();
                    }
                    break;
            }
        }

        private void AddSplitFrame(float frame)
        {
            int index = 0;
            while (index < splitFrames.Count && splitFrames[index] < frame)
            {
                index++;
            }

            splitFrames.Insert(index, frame);

            SplitSegment newSeg = new SplitSegment();
            if (sourceClip != null) newSeg.clipName = sourceClip.name + "_Cut" + (segments.Count + 1);
            segments.Insert(index + 1, newSeg);
        }

        private void RemoveSplitFrame(int index)
        {
            splitFrames.RemoveAt(index);
            segments.RemoveAt(index + 1);
        }

        private void ExecuteCut()
        {
            string sourcePath = AssetDatabase.GetAssetPath(sourceClip);
            string directory = string.IsNullOrEmpty(sourcePath) ? "Assets" : Path.GetDirectoryName(sourcePath);

            float fps = sourceClip.frameRate;
            float totalFrames = sourceClip.length * fps;
            int savedCount = 0;

            for (int i = 0; i < segments.Count; i++)
            {
                if (!segments[i].export) continue;

                float startFrame = i == 0 ? 0 : splitFrames[i - 1];
                float endFrame = i == segments.Count - 1 ? totalFrames : splitFrames[i];

                float startTime = startFrame / fps;
                float endTime = endFrame / fps;

                if (startTime >= endTime) continue;

                AnimationClip newClip = CreatePartialClip(sourceClip, startTime, endTime);
                newClip.name = segments[i].clipName;

                string suggestedPath = Path.Combine(directory, segments[i].clipName + ".anim").Replace("\\", "/");
                string savePath = AssetDatabase.GenerateUniqueAssetPath(suggestedPath);

                AssetDatabase.CreateAsset(newClip, savePath);
                Debug.Log($"[{newClip.name}] を保存しました: {savePath}");
                savedCount++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (savedCount > 0)
            {
                EditorUtility.DisplayDialog("完了", $"{savedCount}個のアニメーションを保存しました。\n保存先: {directory}", "OK");
            }
        }

        private AnimationClip CreatePartialClip(AnimationClip origClip, float startTime, float endTime)
        {
            AnimationClip newClip = new AnimationClip();
            newClip.frameRate = origClip.frameRate;

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(origClip);
            AnimationUtility.SetAnimationClipSettings(newClip, settings);

            // --- Float Curves ---
            EditorCurveBinding[] curveBindings = AnimationUtility.GetCurveBindings(origClip);
            foreach (var binding in curveBindings)
            {
                AnimationCurve sourceCurve = AnimationUtility.GetEditorCurve(origClip, binding);
                AnimationCurve newCurve = new AnimationCurve();

                bool hasStartKey = false;
                bool hasEndKey = false;

                for (int i = 0; i < sourceCurve.keys.Length; i++)
                {
                    Keyframe key = sourceCurve.keys[i];
                    if (key.time >= startTime - 0.0001f && key.time <= endTime + 0.0001f)
                    {
                        Keyframe newKey = key;
                        newKey.time -= startTime;
                        newCurve.AddKey(newKey);

                        if (Mathf.Abs(newKey.time) < 0.0001f) hasStartKey = true;
                        if (Mathf.Abs(newKey.time - (endTime - startTime)) < 0.0001f) hasEndKey = true;
                    }
                }

                if (!hasStartKey && sourceCurve.keys.Length > 0)
                {
                    float val = sourceCurve.Evaluate(startTime);
                    Keyframe k = new Keyframe(0f, val);

                    if (CheckIfStep(sourceCurve, startTime))
                    {
                        k.inTangent = float.PositiveInfinity;
                        k.outTangent = float.PositiveInfinity;
                    }
                    newCurve.AddKey(k);
                }

                if (!hasEndKey && sourceCurve.keys.Length > 0)
                {
                    float val = sourceCurve.Evaluate(endTime);
                    Keyframe k = new Keyframe(endTime - startTime, val);

                    if (CheckIfStep(sourceCurve, endTime))
                    {
                        k.inTangent = float.PositiveInfinity;
                        k.outTangent = float.PositiveInfinity;
                    }
                    newCurve.AddKey(k);
                }

                if (newCurve.keys.Length > 0)
                {
                    AnimationUtility.SetEditorCurve(newClip, binding, newCurve);
                }
            }

            // --- Object Reference Curves ---
            EditorCurveBinding[] objBindings = AnimationUtility.GetObjectReferenceCurveBindings(origClip);
            foreach (var binding in objBindings)
            {
                ObjectReferenceKeyframe[] sourceKeys = AnimationUtility.GetObjectReferenceCurve(origClip, binding);
                List<ObjectReferenceKeyframe> newKeys = new List<ObjectReferenceKeyframe>();

                ObjectReferenceKeyframe? lastKeyBeforeStart = null;

                foreach (var key in sourceKeys)
                {
                    if (key.time >= startTime - 0.0001f && key.time <= endTime + 0.0001f)
                    {
                        ObjectReferenceKeyframe newKey = new ObjectReferenceKeyframe();
                        newKey.time = key.time - startTime;
                        newKey.value = key.value;
                        newKeys.Add(newKey);
                    }
                    if (key.time <= startTime)
                    {
                        lastKeyBeforeStart = key;
                    }
                }

                if ((newKeys.Count == 0 || newKeys[0].time > 0.0001f) && lastKeyBeforeStart.HasValue)
                {
                    ObjectReferenceKeyframe startKey = new ObjectReferenceKeyframe();
                    startKey.time = 0f;
                    startKey.value = lastKeyBeforeStart.Value.value;
                    newKeys.Insert(0, startKey);
                }

                if (newKeys.Count > 0)
                {
                    AnimationUtility.SetObjectReferenceCurve(newClip, binding, newKeys.ToArray());
                }
            }

            // --- Animation Events ---
            AnimationEvent[] events = AnimationUtility.GetAnimationEvents(origClip);
            List<AnimationEvent> newEvents = new List<AnimationEvent>();
            foreach (var ev in events)
            {
                if (ev.time >= startTime && ev.time <= endTime)
                {
                    AnimationEvent newEv = new AnimationEvent();
                    newEv.time = ev.time - startTime;
                    newEv.functionName = ev.functionName;
                    newEv.stringParameter = ev.stringParameter;
                    newEv.floatParameter = ev.floatParameter;
                    newEv.intParameter = ev.intParameter;
                    newEv.objectReferenceParameter = ev.objectReferenceParameter;
                    newEv.messageOptions = ev.messageOptions;
                    newEvents.Add(newEv);
                }
            }
            if (newEvents.Count > 0)
            {
                AnimationUtility.SetAnimationEvents(newClip, newEvents.ToArray());
            }

            return newClip;
        }

        private bool CheckIfStep(AnimationCurve curve, float time)
        {
            for (int i = curve.keys.Length - 1; i >= 0; i--)
            {
                if (curve.keys[i].time <= time)
                {
                    return float.IsInfinity(curve.keys[i].outTangent);
                }
            }
            return false;
        }
    }
}
