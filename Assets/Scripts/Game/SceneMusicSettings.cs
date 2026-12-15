using System.Collections.Generic;
using SoundSystem;
using UnityEngine;

/// <summary>試合シーン以外のBGMをシーン名ごとに設定します。</summary>
[CreateAssetMenu(fileName = "SceneMusicSettings", menuName = "Sound/Scene Music Settings")]
public sealed class SceneMusicSettings : ScriptableObject
{
	[System.Serializable]
	private sealed class SceneEntry
	{
		[SerializeField, Tooltip("Build Settingsに登録されたシーン名 (拡張子なし) です。")] private string m_SceneName;
		[SerializeField] private SoundData m_Music;
		internal string SceneName => m_SceneName;
		internal SoundData Music => m_Music;
	}
	[SerializeField] private SceneEntry[] m_Scenes;

	internal IEnumerable<SoundData> EnumeratePreloadTracks()
	{
		if (m_Scenes == null)
		{
			yield break;
		}
		foreach (var entry in m_Scenes)
		{
			if (entry != null)
			{
				yield return entry.Music;
			}
		}
	}

	internal SoundData FindTrack(string sceneName)
	{
		if (m_Scenes == null) return null;
		foreach (var entry in m_Scenes)
		{
			if (entry != null && entry.SceneName == sceneName) return entry.Music;
		}
		return null;
	}
}
