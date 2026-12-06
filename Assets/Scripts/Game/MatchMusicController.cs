using SoundSystem;
using UnityEngine;

/// <summary>同期済みの時計から試合の曲を選び、曲が変わったときだけ再生を依頼します。</summary>
internal sealed class MatchMusicController
{
	private SoundData m_Track;
	private SoundHandle m_Current;
	private SoundHandle m_Previous;
	internal bool WaitingForRestartEnd { get; private set; }

	internal void Refresh(MatchManager match, int remaining, MatchMusicSettings settings, SoundData fallback, SoundManager manager, Transform origin)
	{
		if (manager == null || match.MatchState != MatchManager.EMatchState.Playing) return;
		double elapsed = match.GoalScoringTeam == ETeamType.None ? -1d : match.PlaySegmentElapsedSeconds;
		WaitingForRestartEnd = settings != null && settings.InRestartWindow(elapsed);
		SoundData next = settings != null ? settings.SelectTrack(match.MatchDurationSeconds, remaining, elapsed) : fallback;
		if (next == m_Track) return;
		if (next == null)
		{
			Stop(manager, true);
			return;
		}
		SoundHandle handle = manager.PlayBgm(next, origin);
		if (!handle.IsValid) return;
		m_Previous = m_Current;
		m_Current = handle;
		m_Track = next;
	}

	internal void Stop(SoundManager manager, bool fade)
	{
		WaitingForRestartEnd = false;
		// 再開準備からカウントダウンに進んでも、進行中のフェードを最初からやり直さないようにします。
		if (fade && m_Track == null) return;
		m_Track = null;
		if (manager == null) return;
		manager.Stop(m_Previous);
		if (fade) manager.FadeOut(m_Current);
		else manager.Stop(m_Current);
		if (!fade) m_Current = default;
		m_Previous = default;
	}
}
