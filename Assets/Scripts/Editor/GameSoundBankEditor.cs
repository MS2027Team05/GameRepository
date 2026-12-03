using UnityEditor;
using UnityEngine;

/// <summary>用途と自動割り当て用のWAV名を同じ行に表示し、対応表の順番を保ったまま編集します。</summary>
[CustomEditor(typeof(GameSoundBank))]
internal sealed class GameSoundBankEditor : Editor
{
	private static readonly string[] m_Labels =
	{
		"長押し中", "ロックオン完了", "電力不足", "特殊移動開始", "ボール投げ", "放電",
		"ボールキャッチ", "被スタン", "歩行 (足の接地)", "着地", "リスポーン", "ボールの地形衝突", "メニュー決定", "メニュー移動"
	};

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ManagerPrefab"));
		SerializedProperty sounds = serializedObject.FindProperty("m_Sounds");
		SerializedProperty audiences = serializedObject.FindProperty("m_Audiences");
		if (audiences.arraySize != m_Labels.Length)
		{
			int existing = audiences.arraySize;
			audiences.arraySize = m_Labels.Length;
			for (int i = existing; i < audiences.arraySize; i++)
			{
				audiences.GetArrayElementAtIndex(i).enumValueIndex =
					i < 3 || (i == (int)EGameSound.MenuClick || i == (int)EGameSound.MenuMove) ? (int)ESoundAudience.LocalOnly : (int)ESoundAudience.Everyone;
			}
		}
		for (int i = 0; i < Mathf.Min(sounds.arraySize, m_Labels.Length); i++)
		{
			string name = ((EGameSound)i).ToString();
			var label = new GUIContent(m_Labels[i], $"この用途の再生設定です。Assets/Audios/SE/{name}.wav を置くと同名の設定に割り当てます。");
			EditorGUILayout.PropertyField(sounds.GetArrayElementAtIndex(i), label);
			if (i == (int)EGameSound.BallImpact)
			{
				EditorGUILayout.LabelField("再生対象", "全員 (地形衝突には発生者がいません)");
				continue;
			}
			EditorGUILayout.PropertyField(audiences.GetArrayElementAtIndex(i),
				new GUIContent("再生対象", "本人は操作したプレイヤーです。観戦者は全員・本人以外の音を聞けます。メニュー音の共有は試合参加中に有効です。"));
		}
		serializedObject.ApplyModifiedProperties();
	}
}
