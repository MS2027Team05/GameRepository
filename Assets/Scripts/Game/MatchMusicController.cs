using SoundSystem;
using UnityEngine;

/// <summary>同期済みの時計から試合の曲を選び、曲が変わったときだけ再生を依頼します。</summary>
internal sealed class MatchMusicController
{
	private readonly BgmPlayback m_Playback = new BgmPlayback();
	internal bool WaitingForRestartEnd { get; private set; }

	internal void Refresh(MatchManager match, int remaining, MatchMusicSettings settings, SoundData fallback, SoundManager manager)
	{
		if (match.MatchState != MatchManager.EMatchState.Playing) return;
		double elapsed = match.GoalScoringTeam == ETeamType.None ? -1d : match.PlaySegmentElapsedSeconds;
		WaitingForRestartEnd = settings != null && settings.InRestartWindow(elapsed);
		SoundData next = settings != null ? settings.SelectTrack(match.MatchDurationSeconds, remaining, elapsed) : fallback;
		m_Playback.Select(next, manager);
	}

	internal void Ensure(ref SoundManager manager, Transform origin) => m_Playback.Ensure(ref manager, origin);

	internal void Stop(SoundManager manager, bool fade)
	{
		WaitingForRestartEnd = false;
		m_Playback.Stop(manager, fade);
	}
}
