using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(GameSoundBank))]
internal sealed class GameSoundBankEditor : Editor
{
	private static readonly string[] m_Labels =
	{
		"長押し中", "ロックオン完了", "電力不足", "特殊移動開始", "ボール投げ", "放電",
		"ボールキャッチ", "被スタン", "歩行 (足の接地)", "着地", "リスポーン", "ボールの地形衝突", "メニュー決定", "メニュー移動", "ボール飛翔", "カウントダウン",
		"ボール常時音", "風切り音 (BallWind)", "試合開始・再開", "得点音"
	};
	// 表示順だけを変更し、保存済みのenumと配列の対応を維持します。
	private static readonly EGameSound[] m_BallSounds = { EGameSound.BallThrow, EGameSound.BallFlight, EGameSound.BallLoop, EGameSound.BallWind, EGameSound.BallCatch, EGameSound.BallImpact };
	private static readonly EGameSound[] m_ActionSounds = { EGameSound.ActionHold, EGameSound.LockComplete, EGameSound.LowEnergy, EGameSound.SpecialMove, EGameSound.Discharge };
	private static readonly EGameSound[] m_MovementSounds = { EGameSound.Footstep, EGameSound.Landing, EGameSound.Stunned, EGameSound.Respawn };
	private static readonly EGameSound[] m_UiSounds = { EGameSound.MenuClick, EGameSound.MenuMove, EGameSound.Countdown, EGameSound.MatchStart, EGameSound.Goal };
	private static readonly string[] m_TargetLabels = { "本人", "味方", "敵", "観戦者" };
	private const int m_PlayerMask = (int)(ESoundAudience.Self | ESoundAudience.Teammates | ESoundAudience.Opponents);
	private const int m_AllMask = (int)ESoundAudience.Everyone;
	private static readonly string[] m_GlobalLabels = { "プレイヤー", "観戦者" };
	private static readonly int[] m_GlobalFlags = { m_PlayerMask, (int)ESoundAudience.Spectators };

	public override void OnInspectorGUI()
	{
		serializedObject.Update();
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ManagerPrefab"));
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_SpecialMoveHoldSeconds"), new GUIContent("特殊移動 長押し秒数"));
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_FlightSoundDistance"), new GUIContent("飛翔音 発生距離", "投球から最初の衝突までの累積移動距離です。0なら飛翔音を鳴らしません。"));
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ImpactMinSpeed"), new GUIContent("衝突音 最低速度"));
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ImpactFullSpeed"), new GUIContent("衝突音 最大倍率速度"));
		EditorGUILayout.PropertyField(serializedObject.FindProperty("m_ImpactVolumeCurve"), new GUIContent("衝突音 音量カーブ"));
		EditorGUILayout.Space();
		SerializedProperty sounds = serializedObject.FindProperty("m_Sounds");
		SerializedProperty masks = serializedObject.FindProperty("m_AudienceMasks");
		var bank = (GameSoundBank)target;
		int oldMaskSize = masks.arraySize;
		if (oldMaskSize < m_Labels.Length)
		{
			// 配列を拡張する前に旧プリセットから各行の値を取得します。
			var converted = new ESoundAudience[m_Labels.Length];
			for (int i = oldMaskSize; i < converted.Length; i++) converted[i] = bank.GetAudience((EGameSound)i);
			masks.arraySize = m_Labels.Length;
			for (int i = oldMaskSize; i < converted.Length; i++) masks.GetArrayElementAtIndex(i).intValue = (int)converted[i];
		}
		int oldSoundSize = sounds.arraySize;
		if (oldSoundSize < m_Labels.Length)
		{
			sounds.arraySize = m_Labels.Length;
			for (int i = oldSoundSize; i < sounds.arraySize; i++) sounds.GetArrayElementAtIndex(i).objectReferenceValue = null;
		}
		DrawGroup("ボール", m_BallSounds, bank, sounds, masks);
		var speed = serializedObject.FindProperty("m_WindFullSpeed");
		EditorGUILayout.PropertyField(speed, new GUIContent("風音が最大になる速度", speed.tooltip));
		DrawGroup("プレイヤー・アクション", m_ActionSounds, bank, sounds, masks);
		DrawGroup("プレイヤー・移動／状態", m_MovementSounds, bank, sounds, masks);
		DrawGroup("UI・試合", m_UiSounds, bank, sounds, masks);
		serializedObject.ApplyModifiedProperties();
	}

	private void DrawGroup(string title, EGameSound[] cues, GameSoundBank bank, SerializedProperty sounds, SerializedProperty masks)
	{
		EditorGUILayout.Space();
		EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
		foreach (EGameSound cue in cues)
		{
			int index = (int)cue;
			Rect row = EditorGUILayout.GetControlRect();
			float labelWidth = Mathf.Min(108f, row.width * 0.32f);
			float remaining = Mathf.Max(0f, row.width - labelWidth - 8f);
			float maskWidth = Mathf.Min(145f, remaining * 0.43f);
			Rect labelRect = new Rect(row.x, row.y, labelWidth, row.height);
			Rect soundRect = new Rect(labelRect.xMax + 4f, row.y, remaining - maskWidth, row.height);
			Rect maskRect = new Rect(soundRect.xMax + 4f, row.y, maskWidth, row.height);
			EditorGUI.LabelField(labelRect, new GUIContent(m_Labels[index], $"{cue} に使用するSoundDataを指定します。"));
			EditorGUI.PropertyField(soundRect, sounds.GetArrayElementAtIndex(index), GUIContent.none);
			DrawAudienceDropdown(maskRect, bank, masks.GetArrayElementAtIndex(index), index);
		}
	}

	/// <summary>対象を複数回選択しても、ポップアップを閉じません。</summary>
	private void DrawAudienceDropdown(Rect rect, GameSoundBank bank, SerializedProperty mask, int index)
	{
		bool global = GameSoundBank.UsesGlobalAudience((EGameSound)index);
		int value = mask.intValue & m_AllMask;
		string summary = GetSelectionLabel(value, global);
		string tooltip = global ? "プレイヤーと観戦者を選択します。" : "味方は本人を含みません。全員で一括選択・解除できます。";
		if (!EditorGUI.DropdownButton(rect, new GUIContent(summary, tooltip), FocusType.Passive, EditorStyles.popup))
		{
			return;
		}
		serializedObject.ApplyModifiedProperties();
		PopupWindow.Show(rect, new AudiencePopup(this, bank, index, rect.width));
	}

	private static string GetSelectionLabel(int value, bool global)
	{
		if (value == m_AllMask) return "全員";
		if (value == 0) return "なし";
		string[] labels = global ? m_GlobalLabels : m_TargetLabels;
		string result = string.Empty;
		for (int i = 0; i < labels.Length; i++)
		{
			int flag = global ? m_GlobalFlags[i] : 1 << i;
			if ((value & flag) != 0)
			{
				result = result.Length == 0 ? labels[i] : result + "、" + labels[i];
			}
		}
		return result;
	}

	private sealed class AudiencePopup : PopupWindowContent
	{
		private readonly GameSoundBankEditor m_Inspector;
		private readonly GameSoundBank m_Bank;
		private readonly int m_Index;
		private readonly float m_Width;
		private readonly bool m_Global;

		internal AudiencePopup(GameSoundBankEditor inspector, GameSoundBank bank, int index, float width)
		{
			m_Inspector = inspector;
			m_Bank = bank;
			m_Index = index;
			m_Width = Mathf.Max(150f, width);
			m_Global = GameSoundBank.UsesGlobalAudience((EGameSound)index);
		}

		public override Vector2 GetWindowSize()
		{
			int rows = m_Global ? m_GlobalLabels.Length : m_TargetLabels.Length;
			return new Vector2(m_Width, 12f + (rows + 2) * 22f);
		}

		public override void OnGUI(Rect rect)
		{
			if (m_Bank == null)
			{
				editorWindow.Close();
				return;
			}
			if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
			{
				editorWindow.Close();
				Event.current.Use();
				return;
			}
			using (var serialized = new SerializedObject(m_Bank))
			{
				serialized.Update();
				SerializedProperty masks = serialized.FindProperty("m_AudienceMasks");
				if (m_Index < 0 || m_Index >= masks.arraySize)
				{
					editorWindow.Close();
					return;
				}
				SerializedProperty mask = masks.GetArrayElementAtIndex(m_Index);
				int value = mask.intValue & m_AllMask;
				int next = value;
				Rect line = new Rect(6f, 4f, rect.width - 12f, 20f);
				using (new EditorGUI.DisabledScope(m_Index == (int)EGameSound.BallImpact))
				{
					if (DrawToggle(line, "全員", value == m_AllMask, false))
					{
						next = value == m_AllMask ? 0 : m_AllMask;
					}
					line.y += 22f;
					string[] labels = m_Global ? m_GlobalLabels : m_TargetLabels;
					for (int i = 0; i < labels.Length; i++)
					{
						int flag = m_Global ? m_GlobalFlags[i] : 1 << i;
						bool selected = (next & flag) == flag;
						bool mixed = !selected && (next & flag) != 0;
						if (DrawToggle(line, labels[i], selected, mixed))
						{
							next = selected ? next & ~flag : next | flag;
						}
						line.y += 22f;
					}
				}
				var muted = serialized.FindProperty("m_ReplayMuted");
				int bit = 1 << m_Index;
				if (DrawToggle(line, "リプレイ中に鳴らす", (muted.intValue & bit) == 0, false))
				{
					muted.intValue ^= bit;
					serialized.ApplyModifiedProperties();
					editorWindow.Repaint();
				}
				if (next != value)
				{
					mask.intValue = next;
					serialized.ApplyModifiedProperties();
					if (m_Inspector != null) m_Inspector.Repaint();
					editorWindow.Repaint();
				}
			}
		}

		private static bool DrawToggle(Rect rect, string label, bool selected, bool mixed)
		{
			bool previousMixed = EditorGUI.showMixedValue;
			EditorGUI.showMixedValue = mixed;
			EditorGUI.BeginChangeCheck();
			EditorGUI.ToggleLeft(rect, label, selected);
			bool changed = EditorGUI.EndChangeCheck();
			EditorGUI.showMixedValue = previousMixed;
			return changed;
		}
	}
}
