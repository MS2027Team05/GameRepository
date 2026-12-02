using UnityEditor;
using UnityEngine;

/// <summary>用途と自動割り当て用のWAV名を同じ行に表示し、対応表の順番を保ったまま編集します。</summary>
[CustomEditor(typeof(GameSoundBank))]
internal sealed class GameSoundBankEditor : Editor
{
	private static readonly string[] m_Labels =
	{
		"長押し中", "ロックオン完了", "電力不足", "特殊移動開始", "ボール投げ", "放電",
		"ボールキャッチ", "被スタン", "歩行 (足の接地)", "着地", "リスポーン", "ボールの地形衝突", "メニュー決定"
	};

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ManagerPrefab"));
		SerializedProperty sounds = serializedObject.FindProperty("m_Sounds");
		for (int i = 0; i < Mathf.Min(sounds.arraySize, m_Labels.Length); i++)
		{
			string name = ((EGameSound)i).ToString();
			var label = new GUIContent(m_Labels[i], $"この用途の再生設定です。Assets/Audios/SE/{name}.wav を置くと同名の設定に割り当てます。");
			EditorGUILayout.PropertyField(sounds.GetArrayElementAtIndex(i), label);
		}
		serializedObject.ApplyModifiedProperties();
	}
}
