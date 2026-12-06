using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

/// <summary>シーンと曲の対応を一覧にし、選んだ曲のフェード時間を同じ行で編集します。</summary>
[CustomEditor(typeof(SceneMusicSettings))]
internal sealed class SceneMusicSettingsEditor : Editor
{
	private ReorderableList m_Scenes;
	private static readonly GUIContent m_SceneLabel = new GUIContent("シーン名", "ビルドに登録したシーン名を拡張子なしで入力します。");
	private static readonly GUIContent m_TrackLabel = new GUIContent("BGM", "このシーンで再生する曲のSoundDataを選びます。");
	private static readonly GUIContent m_EnterLabel = new GUIContent("入るとき (秒)", "曲の再生開始から設定音量までの秒数です。0で即座に立ち上がります。");
	private static readonly GUIContent m_ExitLabel = new GUIContent("出るとき (秒)", "シーンを離れるときに曲が消えるまでの秒数です。0で即座に停止します。");

	private void OnEnable()
	{
		m_Scenes = new ReorderableList(serializedObject, serializedObject.FindProperty("m_Scenes"), true, true, true, true);
		m_Scenes.drawHeaderCallback = rect => EditorGUI.LabelField(rect, "シーンごとのBGM");
		m_Scenes.elementHeight = 4f * (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing) + 4f;
		m_Scenes.drawElementCallback = DrawScene;
	}

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		EditorGUILayout.HelpBox("秒数は割り当てたSoundDataに保存されます。同じ曲を使う他のシーンにも反映されます。", MessageType.Info);
		m_Scenes.DoLayoutList();
		serializedObject.ApplyModifiedProperties();
	}

	private void DrawScene(Rect rect, int index, bool active, bool focused)
	{
		var entry = m_Scenes.serializedProperty.GetArrayElementAtIndex(index);
		var track = entry.FindPropertyRelative("m_Music");
		rect.y += 2f;
		rect.height = EditorGUIUtility.singleLineHeight;
		float step = rect.height + EditorGUIUtility.standardVerticalSpacing;
		EditorGUI.PropertyField(rect, entry.FindPropertyRelative("m_SceneName"), m_SceneLabel);
		rect.y += step;
		EditorGUI.PropertyField(rect, track, m_TrackLabel);
		rect.y += step;
		if (track.objectReferenceValue == null)
		{
			EditorGUI.LabelField(rect, "BGMを選ぶとフェード時間を編集できます。");
			return;
		}

		// 曲のプロパティを直接編集し、SoundData側の最小値制限とUndoを利用します。
		using var music = new SerializedObject(track.objectReferenceValue);
		EditorGUI.PropertyField(rect, music.FindProperty("m_FadeInDuration"), m_EnterLabel);
		rect.y += step;
		EditorGUI.PropertyField(rect, music.FindProperty("m_FadeOutDuration"), m_ExitLabel);
		music.ApplyModifiedProperties();
	}
}
