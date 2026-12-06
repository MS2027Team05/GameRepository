using System;
using System.Collections.Generic;
using SoundSystem;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Resourcesに追加した音声素材を、対応するSoundDataの先頭の空き欄に割り当てます。
/// </summary>
/// <remarks>
/// 1. 素材の読み込みと移動を受け取り、対応表にあるパスだけを集めます。
/// 2. Unityのインポートが終わってから、SEとBGMそれぞれの設定アセットを開きます。
/// 3. 先頭が設定済みなら手動の選択を維持します。追加クリップや個別音量も保持します。
/// </remarks>
internal sealed class MatchSoundClipImporter : AssetPostprocessor
{
	private const string m_AudioRoot = "Assets/Audios/Resources/";
	private static readonly Dictionary<string, string> m_Bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ m_AudioRoot + "SE/MatchStart.wav", "MatchStart" },
		{ m_AudioRoot + "SE/Goal.wav", "Goal" },
		{ m_AudioRoot + "SE/BallLoop.wav", "BallLoop" },
		{ m_AudioRoot + "SE/ActionHold.wav", "ActionHold" },
		{ m_AudioRoot + "SE/LockComplete.wav", "LockComplete" },
		{ m_AudioRoot + "SE/LowEnergy.wav", "LowEnergy" },
		{ m_AudioRoot + "SE/SpecialMove.wav", "SpecialMove" },
		{ m_AudioRoot + "SE/BallThrow.wav", "BallThrow" },
		{ m_AudioRoot + "SE/BallWind_Full.wav", "BallWind" },
		{ m_AudioRoot + "SE/BallFlight.wav", "BallFlight" },
		{ m_AudioRoot + "SE/Countdown.wav", "Count" },
		{ m_AudioRoot + "SE/Discharge.wav", "Discharge" },
		{ m_AudioRoot + "SE/BallCatch.wav", "BallCatch" },
		{ m_AudioRoot + "SE/Stunned.wav", "Stunned" },
		{ m_AudioRoot + "SE/FootSE.mp3", "Footstep" },
		{ m_AudioRoot + "SE/Landing.wav", "Landing" },
		{ m_AudioRoot + "SE/Respawn.wav", "Respawn" },
		{ m_AudioRoot + "SE/BallImpact.wav", "BallImpact" },
		{ m_AudioRoot + "SE/MenuClick.wav", "MenuClick" },
		{ m_AudioRoot + "SE/MenuMove.wav", "MenuMove" },
		{ m_AudioRoot + "BGM/BGM_Opening.wav", "BGM/BGM_Opening" },
		{ m_AudioRoot + "BGM/BGM_Middle.wav", "BGM/BGM_Middle" },
		{ m_AudioRoot + "BGM/BGM_Final.wav", "BGM/BGM_Final" },
		{ m_AudioRoot + "BGM/BGM_Restart.wav", "BGM/BGM_Restart" },
		{ m_AudioRoot + "BGM/BGM_Replay.wav", "BGM/BGM_Reply" }
	};

	private static readonly HashSet<string> m_Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
	{
		Queue(importedAssets);
		Queue(movedAssets);
		if (m_Pending.Count > 0)
		{
			EditorApplication.delayCall -= ApplyPending;
			EditorApplication.delayCall += ApplyPending;
		}
	}

	private static void Queue(string[] paths)
	{
		foreach (string path in paths)
		{
			if (m_Bindings.ContainsKey(path))
			{
				m_Pending.Add(path);
			}
		}
	}

	[MenuItem("Tools/Sound/試合用WAVの割り当てを更新")]
	private static void RefreshAll()
	{
		foreach (string path in m_Bindings.Keys)
		{
			m_Pending.Add(path);
		}
		ApplyPending();
	}

	private static void ApplyPending()
	{
		foreach (string path in m_Pending)
		{
			string name = m_Bindings[path];
			SoundData data = AssetDatabase.LoadAssetAtPath<SoundData>($"Assets/Audios/Data/{name}.asset");
			if (data == null || data.GetClip(0) != null) continue;
			AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
			if (clip == null) continue;

			using var serialized = new SerializedObject(data);
			SerializedProperty clips = serialized.FindProperty("m_Entries");
			if (clips.arraySize == 0)
			{
				clips.arraySize = 1;
				clips.GetArrayElementAtIndex(0).FindPropertyRelative("m_Gain").floatValue = 1f;
			}
			clips.GetArrayElementAtIndex(0).FindPropertyRelative("m_Clip").objectReferenceValue = clip;
			serialized.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(data);
		}
		m_Pending.Clear();
	}
}
