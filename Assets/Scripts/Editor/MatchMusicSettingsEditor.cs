using UnityEditor;
using UnityEngine;

/// <summary>試合内の区間を割合で表示し、各曲のSoundDataにあるフェード時間をその場で編集します。</summary>
[CustomEditor(typeof(MatchMusicSettings))]
internal sealed class MatchMusicSettingsEditor : Editor
{
	public override void OnInspectorGUI()
	{
		DrawDefaultInspector();
		serializedObject.Update();
		int final = serializedObject.FindProperty("m_FinalPercent").intValue;
		Rect bar = EditorGUILayout.GetControlRect(false, 12f);
		DrawSection(bar, 0, final, new Color(0.25f, 0.65f, 0.45f));
		DrawSection(bar, final, 100, new Color(0.88f, 0.49f, 0.23f));
		EditorGUILayout.LabelField($"序盤 0%　｜　終盤 {final}%");
		EditorGUILayout.Space();
		EditorGUILayout.LabelField("各曲のフェード時間 (秒)", EditorStyles.boldLabel);
		DrawFades("m_Opening");
		DrawFades("m_Final");
	}

	private static void DrawSection(Rect bar, int start, int end, Color color)
	{
		EditorGUI.DrawRect(new Rect(bar.x + bar.width * start / 100f, bar.y,
			bar.width * (end - start) / 100f, bar.height), color);
	}

	private void DrawFades(string field)
	{
		SerializedProperty track = serializedObject.FindProperty(field);
		if (track.objectReferenceValue == null) return;
		using (var sound = new SerializedObject(track.objectReferenceValue))
		{
			EditorGUILayout.LabelField(track.displayName, track.objectReferenceValue.name);
			EditorGUILayout.PropertyField(sound.FindProperty("m_FadeInDuration"), new GUIContent("開始", "この曲が設定音量に達するまでの秒数です。同じSoundDataを使う場所にも反映されます。"));
			EditorGUILayout.PropertyField(sound.FindProperty("m_FadeOutDuration"), new GUIContent("終了", "この曲が無音になるまでの秒数です。0なら即時停止します。"));
			sound.ApplyModifiedProperties();
		}
	}
}
