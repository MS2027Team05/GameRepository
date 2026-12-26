using System.Collections;
using System.Collections.Generic;
using SoundSystem;
using Unity.Profiling;
using UnityEngine;

/// <summary>各端末で音声の準備要求と状態確認を行います。再生やシーン遷移は担当しません。</summary>
internal static class AudioPreloader
{
	private static readonly ProfilerMarker m_PrepareMarker = new ProfilerMarker("Sound.Audio.Prepare");
	private static SceneMusicSettings m_SceneSettings;
	private static MatchMusicSettings m_MatchSettings;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	private static void Reset()
	{
		m_SceneSettings = null;
		m_MatchSettings = null;
	}

	// 起動時は1つのSoundDataごとに要求を分散します。
	internal static IEnumerator PrepareAtStartup(SceneMusicSettings settings)
	{
		if (settings != null)
		{
			m_SceneSettings = settings;
		}
		foreach (SoundData track in EnumerateTracks())
		{
			PrepareTrack(track);
			yield return null;
		}
	}

	internal static void PrepareAll()
	{
		foreach (SoundData track in EnumerateTracks())
		{
			PrepareTrack(track);
		}
	}

	private static IEnumerable<SoundData> EnumerateTracks()
	{
		foreach (SoundData track in GameSoundBank.EnumeratePreloadTracks())
		{
			yield return track;
		}

		if (m_MatchSettings == null)
		{
			m_MatchSettings = Resources.Load<MatchMusicSettings>("MatchMusicSettings");
		}
		if (m_MatchSettings != null)
		{
			if (m_MatchSettings.TutorialTrack != m_MatchSettings.OpeningTrack &&
				m_MatchSettings.TutorialTrack != m_MatchSettings.FinalTrack)
			{
				yield return m_MatchSettings.TutorialTrack;
			}
			yield return m_MatchSettings.OpeningTrack;
			if (m_MatchSettings.FinalTrack != m_MatchSettings.OpeningTrack)
			{
				yield return m_MatchSettings.FinalTrack;
			}
		}

		if (m_SceneSettings == null)
		{
			m_SceneSettings = Resources.Load<SceneMusicSettings>("SceneMusicSettings");
		}
		if (m_SceneSettings != null)
		{
			foreach (SoundData track in m_SceneSettings.EnumeratePreloadTracks())
			{
				yield return track;
			}
		}
	}

	internal static void PrepareGameSounds()
	{
		foreach (SoundData track in GameSoundBank.EnumeratePreloadTracks())
		{
			PrepareTrack(track);
		}
	}

	internal static void PrepareMatchMusic(MatchMusicSettings settings, SoundData fallback)
	{
		if (settings == null)
		{
			PrepareTrack(fallback);
			return;
		}
		if (settings.TutorialTrack != settings.OpeningTrack && settings.TutorialTrack != settings.FinalTrack)
		{
			PrepareTrack(settings.TutorialTrack);
		}
		PrepareTrack(settings.OpeningTrack);
		if (settings.FinalTrack != settings.OpeningTrack)
		{
			PrepareTrack(settings.FinalTrack);
		}
	}

	internal static bool IsLoading(SoundData track)
	{
		if (track == null)
		{
			return false;
		}
		for (int i = 0; i < track.ClipCount; i++)
		{
			AudioClip clip = track.GetClip(i);
			if (clip != null && clip.loadState == AudioDataLoadState.Loading)
			{
				return true;
			}
		}
		return false;
	}

	internal static void PrepareTrack(SoundData track)
	{
		if (track == null)
		{
			return;
		}
		using (m_PrepareMarker.Auto())
		{
			for (int i = 0; i < track.ClipCount; i++)
			{
				AudioClip clip = track.GetClip(i);
				if (clip == null)
				{
					continue;
				}
				switch (clip.loadState)
				{
					case AudioDataLoadState.Unloaded:
						SoundManager.ReportBgmDebug(clip, "事前ロード要求", SoundManager.EBgmDebugCategory.Preload);
						if (clip.LoadAudioData())
						{
							SoundManager.ReportBgmDebug(clip, "ロード受付", SoundManager.EBgmDebugCategory.Preload);
						}
						else
						{
							SoundManager.ReportBgmDebug(clip, "ロード失敗", SoundManager.EBgmDebugCategory.Preload);
							Debug.LogWarning($"音声の事前ロードに失敗しました: {clip.name}", clip);
						}
						break;
					case AudioDataLoadState.Loaded:
						SoundManager.ReportBgmDebug(clip, "既にロード済み", SoundManager.EBgmDebugCategory.Preload);
						break;
					case AudioDataLoadState.Loading:
						SoundManager.ReportBgmDebug(clip, "ロード状態確認", SoundManager.EBgmDebugCategory.Preload);
						break;
					case AudioDataLoadState.Failed:
						SoundManager.ReportBgmDebug(clip, "ロード失敗", SoundManager.EBgmDebugCategory.Preload);
						Debug.LogWarning($"音声のロード状態がFailedです: {clip.name}", clip);
						break;
				}
			}
		}
	}
}
