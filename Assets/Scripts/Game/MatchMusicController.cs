using SoundSystem;
using Unity.Profiling;
using UnityEngine;

/// <summary>試合状態に応じてBGMの選曲、継続、停止および音量を管理します。</summary>
internal sealed class MatchMusicController
{
	private static readonly ProfilerMarker m_PrepareMarker = new ProfilerMarker("Sound.Bgm.Prepare");
	private readonly BgmPlayback m_Playback = new BgmPlayback();
	private MatchManager.EMatchState? m_State;
	private SoundData m_Track;
	private SoundData m_RestartTrack;
	private bool m_HasPlayed;
	private bool m_ReplayEnded;
	private float m_Gain = 1f;
	private float m_ReplayStartGain;
	private bool m_Restoring;
	private float m_RestoreStartGain;
	private double m_RestoreStarted;
	private float m_RestoreSeconds;
	private MatchMusicSettings m_LastSettings;
	private SoundData m_LastFallback;
	private int m_LastRevision;
	private int m_LastRemaining;

	internal void Prepare(MatchMusicSettings settings, SoundData fallback)
	{
		if (settings == null)
		{
			PrepareTrack(fallback);
			return;
		}
		PrepareTrack(settings.OpeningTrack);
		if (settings.FinalTrack != settings.OpeningTrack) PrepareTrack(settings.FinalTrack);
	}

	// 読み込み失敗は試合の開始条件にせず、読み込み中の素材だけを待ちます。
	internal static bool HasPendingPreload(MatchMusicSettings settings, SoundData fallback)
	{
		return settings == null ? IsLoading(fallback) :
			IsLoading(settings.OpeningTrack) || IsLoading(settings.FinalTrack);
	}

	private static bool IsLoading(SoundData track)
	{
		if (track == null) return false;
		for (int i = 0; i < track.ClipCount; i++)
		{
			AudioClip clip = track.GetClip(i);
			if (clip != null && clip.loadState == AudioDataLoadState.Loading) return true;
		}
		return false;
	}

	private static void PrepareTrack(SoundData track)
	{
		if (track == null) return;
		using (m_PrepareMarker.Auto())
		{
			for (int i = 0; i < track.ClipCount; i++)
			{
				AudioClip clip = track.GetClip(i);
				if (clip == null) continue;
				if (clip.loadState == AudioDataLoadState.Unloaded)
				{
					SoundManager.ReportBgmDebug(clip, "事前ロード要求", SoundManager.EBgmDebugCategory.Preload);
					if (clip.LoadAudioData())
					{
						SoundManager.ReportBgmDebug(clip, "ロード受付", SoundManager.EBgmDebugCategory.Preload);
					}
					else
					{
						SoundManager.ReportBgmDebug(clip, "ロード失敗", SoundManager.EBgmDebugCategory.Preload);
						Debug.LogWarning($"BGMの事前ロードに失敗しました: {clip.name}", clip);
					}
				}
				else if (clip.loadState == AudioDataLoadState.Loaded)
				{
					SoundManager.ReportBgmDebug(clip, "既にロード済み", SoundManager.EBgmDebugCategory.Preload);
				}
				else
				{
					SoundManager.ReportBgmDebug(clip, "ロード状態確認", SoundManager.EBgmDebugCategory.Preload);
				}
			}
		}
	}

	internal void HandleState(MatchManager.EMatchState state, MatchManager match, MatchMusicSettings settings, SoundData fallback, SoundManager manager)
	{
		if (m_State == state) return;
		MatchManager.EMatchState? previous = m_State;
		m_State = state;
		if (state != MatchManager.EMatchState.Waiting && match.GoalScoringTeam != ETeamType.None)
		{
			m_HasPlayed = true;
		}
		switch (state)
		{
			case MatchManager.EMatchState.Waiting:
				Stop(manager, false);
				m_State = state;
				break;
			case MatchManager.EMatchState.PreparingRestart:
				StopForRestart(manager);
				break;
			case MatchManager.EMatchState.OpeningCutscene:
				m_ReplayEnded = false;
				SetGain(manager, 1f);
				Select(settings != null ? settings.OpeningTrack : fallback, manager);
				break;
			case MatchManager.EMatchState.Countdown:
				if (m_HasPlayed)
				{
					StopForRestart(manager);
				}
				else
				{
					SetGain(manager, settings != null ? settings.CountdownVolumeScale : 0f);
					Select(settings != null ? settings.OpeningTrack : fallback, manager);
				}
				break;
			case MatchManager.EMatchState.Playing:
				bool initialKickoff = !m_HasPlayed && previous == MatchManager.EMatchState.Countdown;
				m_HasPlayed = true;
				m_ReplayEnded = false;
				if (initialKickoff)
				{
					BeginRestore(settings, manager);
				}
				else
				{
					SetGain(manager, 1f);
					Select(m_RestartTrack != null ? m_RestartTrack : SelectMatchTrack(match, settings, fallback), manager);
				}
				m_RestartTrack = null;
				RememberSelection(match, settings, fallback);
				break;
			case MatchManager.EMatchState.GoalCelebration:
				m_HasPlayed = true;
				if (!m_ReplayEnded) CaptureRestartTrack(manager);
				break;
			case MatchManager.EMatchState.GoalReplay:
				m_HasPlayed = true;
				if (!m_ReplayEnded) CaptureRestartTrack(manager);
				break;
			case MatchManager.EMatchState.Finished:
				Stop(manager, true);
				m_State = state;
				break;
		}
	}

	internal void Update(MatchManager match, MatchMusicSettings settings, SoundData fallback, ref SoundManager manager, Transform origin)
	{
		if (match == null || m_ReplayEnded || ReplayPlayer.IsReplayActive) return;
		if (m_State == MatchManager.EMatchState.Playing)
		{
			bool settingsChanged = settings != m_LastSettings || fallback != m_LastFallback ||
				(settings != null && settings.Revision != m_LastRevision);
			if (settingsChanged || match.RemainingTimeSeconds != m_LastRemaining)
			{
				RememberSelection(match, settings, fallback);
				if (settingsChanged) Prepare(settings, fallback);
				if (match.RemainingTimeSeconds > 0) Select(SelectMatchTrack(match, settings, fallback), manager);
			}
		}
		if (m_Restoring)
		{
			float progress = Mathf.Clamp01((float)((Time.unscaledTimeAsDouble - m_RestoreStarted) / m_RestoreSeconds));
			SetGain(manager, Mathf.Lerp(m_RestoreStartGain, 1f, progress));
			if (progress >= 1f) m_Restoring = false;
		}
		// 得点演出とリプレイでは新しい曲を開始せず、鳴っている曲だけを維持します。
		if (m_State == MatchManager.EMatchState.Playing || m_State == MatchManager.EMatchState.OpeningCutscene ||
			(m_State == MatchManager.EMatchState.Countdown && !m_HasPlayed))
		{
			m_Playback.Ensure(ref manager, origin, m_Gain, waitForLoad: true);
		}
	}

	private static SoundData SelectMatchTrack(MatchManager match, MatchMusicSettings settings, SoundData fallback)
	{
		return settings != null ? settings.SelectTrack(match.MatchDurationSeconds, match.RemainingTimeSeconds) : fallback;
	}

	private void RememberSelection(MatchManager match, MatchMusicSettings settings, SoundData fallback)
	{
		m_LastSettings = settings;
		m_LastFallback = fallback;
		m_LastRevision = settings != null ? settings.Revision : 0;
		m_LastRemaining = match.RemainingTimeSeconds;
	}

	private void Select(SoundData track, SoundManager manager)
	{
		m_Track = track;
		m_Playback.Select(track, manager);
	}

	private void BeginRestore(MatchMusicSettings settings, SoundManager manager)
	{
		m_RestoreSeconds = settings != null ? settings.CountdownRestoreSeconds : 0f;
		m_RestoreStartGain = m_Gain;
		m_RestoreStarted = Time.unscaledTimeAsDouble;
		m_Restoring = m_RestoreSeconds > 0f && m_Gain < 1f;
		if (!m_Restoring) SetGain(manager, 1f);
	}

	private void SetGain(SoundManager manager, float gain)
	{
		m_Gain = Mathf.Clamp01(gain);
		m_Playback.SetVolume(manager, m_Gain);
	}

	private void CaptureRestartTrack(SoundManager manager)
	{
		if (m_RestartTrack == null)
		{
			// 切り替え要求が未再生なら、実際に鳴っていた曲を優先します。
			m_RestartTrack = manager != null && manager.IsActive(m_Playback.Current) ? m_Playback.StartedTrack : m_Track;
		}
		Select(m_RestartTrack, manager);
	}

	internal void BeginReplay(SoundManager manager)
	{
		if (m_ReplayEnded) return;
		CaptureRestartTrack(manager);
		m_Restoring = false;
		m_ReplayStartGain = m_Gain;
	}

	internal void UpdateReplay(float elapsed, float duration, float speed, SoundManager manager)
	{
		if (m_ReplayEnded || m_Track == null || speed <= 0f) return;
		float fadeLength = Mathf.Min(duration * 0.5f, m_Track.FadeOutDuration * speed);
		if (fadeLength <= 0f) return;
		float gain = m_ReplayStartGain * Mathf.Clamp01((duration - elapsed) / fadeLength);
		if (gain < m_Gain) SetGain(manager, gain);
	}

	internal void EndReplay(SoundManager manager)
	{
		m_ReplayEnded = true;
		StopForRestart(manager);
	}

	private void StopForRestart(SoundManager manager)
	{
		m_Restoring = false;
		m_Track = null;
		m_Playback.Stop(manager, false);
	}

	internal void Stop(SoundManager manager, bool fade)
	{
		m_Playback.Stop(manager, fade);
		m_State = null;
		m_Track = null;
		m_RestartTrack = null;
		m_HasPlayed = false;
		m_ReplayEnded = false;
		m_Restoring = false;
		m_Gain = 1f;
		m_LastSettings = null;
		m_LastFallback = null;
	}
}
