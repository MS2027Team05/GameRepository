using System;
using System.Collections.Generic;
using SoundSystem;
using UnityEditor;
using UnityEngine;

/// <summary>決められた試合用WAVが取り込まれたとき、対応するSoundDataの先頭Clipを割り当てます。</summary>
/// <remarks>インポート通知に載ったパスだけを照合します。素材を取り除いた場合は試聴用の音に戻します。</remarks>
internal sealed class MatchSoundClipImporter : AssetPostprocessor
{
	private static readonly Dictionary<string, string> m_Bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ "Assets/Audios/SE/MatchStart.wav", "MatchStart" },
		{ "Assets/Audios/SE/Goal.wav", "Goal" },
		{ "Assets/Audios/SE/BallLoop.wav", "BallLoop" },
		{ "Assets/Audios/SE/ActionHold.wav", "ActionHold" },
		{ "Assets/Audios/SE/LockComplete.wav", "LockComplete" },
		{ "Assets/Audios/SE/LowEnergy.wav", "LowEnergy" },
		{ "Assets/Audios/SE/SpecialMove.wav", "SpecialMove" },
		{ "Assets/Audios/SE/BallThrow.wav", "BallThrow" },
		{ "Assets/Audios/SE/Discharge.wav", "Discharge" },
		{ "Assets/Audios/SE/BallCatch.wav", "BallCatch" },
		{ "Assets/Audios/SE/Stunned.wav", "Stunned" },
		{ "Assets/Audios/SE/Footstep.wav", "Footstep" },
		{ "Assets/Audios/SE/Landing.wav", "Landing" },
		{ "Assets/Audios/SE/Respawn.wav", "Respawn" },
		{ "Assets/Audios/SE/BallImpact.wav", "BallImpact" },
		{ "Assets/Audios/SE/MenuClick.wav", "MenuClick" },
		{ "Assets/Audios/BGM/MatchBgm.wav", "MatchBgm" }
	};

	private static readonly HashSet<string> m_Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
	{
		Queue(importedAssets);
		Queue(deletedAssets);
		Queue(movedAssets);
		Queue(movedFromAssetPaths);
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
			if (data == null)
			{
				continue;
			}
			AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
			if (clip == null && name != "MatchBgm")
			{
				clip = AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audios/Data/Preview/{name}.wav");
			}
			if (data.GetClip(0) == clip && (clip != null || data.ClipCount == 0))
			{
				continue;
			}
			SerializedObject serialized = new SerializedObject(data);
			SerializedProperty clips = serialized.FindProperty("m_Clips");
			if (clip == null)
			{
				if (clips.arraySize > 0)
				{
					clips.GetArrayElementAtIndex(0).objectReferenceValue = null;
					clips.DeleteArrayElementAtIndex(0);
				}
			}
			else
			{
				if (clips.arraySize == 0)
				{
					clips.arraySize = 1;
				}
				clips.GetArrayElementAtIndex(0).objectReferenceValue = clip;
			}
			serialized.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(data);
		}
		m_Pending.Clear();
	}
}
