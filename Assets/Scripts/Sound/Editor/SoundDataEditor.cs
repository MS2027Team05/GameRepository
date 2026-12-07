using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>音の分類を先頭にまとめ、保存済みのループ設定を単発・ループの選択肢で表示します。</summary>
	[CustomEditor(typeof(SoundData)), CanEditMultipleObjects]
	internal sealed class SoundDataEditor : Editor
	{
		private static readonly GUIContent[] m_Formats = { new GUIContent("単発"), new GUIContent("ループ") };
		private static readonly string[] m_Excluded = { "m_Script", "m_Entries", "m_Category", "m_Position", "m_Loop", "m_Lifetime" };

		private ReorderableList m_Clips;

		private void OnEnable()
		{
			SerializedProperty entries = serializedObject.FindProperty("m_Entries");
			m_Clips = new ReorderableList(serializedObject, entries, true, true, true, true);
			m_Clips.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "音声素材と個別音量 (倍)");
			m_Clips.elementHeight = 2f * (EditorGUIUtility.singleLineHeight + 3f);
			m_Clips.drawElementCallback = (rect, index, active, focused) =>
			{
				SerializedProperty row = entries.GetArrayElementAtIndex(index);
				rect.height = EditorGUIUtility.singleLineHeight;
				rect.y += 1f;
				EditorGUI.PropertyField(rect, row.FindPropertyRelative("m_Clip"), GUIContent.none);
				rect.y += rect.height + 2f;
				var gain = row.FindPropertyRelative("m_Gain");
				EditorGUI.PropertyField(rect, gain, new GUIContent("素材倍率", gain.tooltip));
			};
			m_Clips.onAddCallback = list =>
			{
				int i = entries.arraySize++;
				var row = entries.GetArrayElementAtIndex(i);
				row.FindPropertyRelative("m_Clip").objectReferenceValue = null;
				row.FindPropertyRelative("m_Gain").floatValue = 1f;
				row.FindPropertyRelative("m_Id").stringValue = System.Guid.NewGuid().ToString("N");
				list.index = i;
			};
		}

		public override void OnInspectorGUI()
		{
			if (Application.isPlaying)
			{
				EditorGUILayout.HelpBox("共有アセットを編集中です。音量・ピッチ・ループ・空間設定は再生中の音にも反映されます。クリップの選択とフェードイン時間は次回の再生から使われます。", MessageType.Info);
			}
			serializedObject.Update();
			DrawField("m_Category", "カテゴリ");
			DrawField("m_Position", "再生位置");
			SerializedProperty loop = serializedObject.FindProperty("m_Loop");
			Rect rect = EditorGUILayout.GetControlRect();
			GUIContent label = EditorGUI.BeginProperty(rect, new GUIContent("再生形式", loop.tooltip), loop);
			EditorGUI.BeginChangeCheck();
			int format = EditorGUI.Popup(rect, label, loop.boolValue ? 1 : 0, m_Formats);
			if (EditorGUI.EndChangeCheck())
			{
				loop.boolValue = format == 1;
			}
			EditorGUI.EndProperty();
			DrawField("m_Lifetime", "寿命");
			if (!serializedObject.isEditingMultipleObjects)
			{
				m_Clips.DoLayoutList();
				EditorGUILayout.HelpBox("1倍で元の音量です。増幅した音が重なると音割れする場合があります。", MessageType.None);
			}
			else EditorGUILayout.LabelField("素材の並べ替え・音量調整はアセットを1件選択して行います。");
			DrawPropertiesExcluding(serializedObject, m_Excluded);
			serializedObject.ApplyModifiedProperties();
			foreach (SoundData data in targets)
			{
				if (!data.TryValidate(out string error) ||
					(data.Position != ESoundPosition.TwoDimensional && !data.TryValidateSpatial(out error)))
				{
					EditorGUILayout.HelpBox($"{data.name} を再生できません。{error}", MessageType.Warning);
				}
			}
		}

		private void DrawField(string name, string label)
		{
			SerializedProperty property = serializedObject.FindProperty(name);
			EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip));
		}
	}
}
