using SoundSystem;
using Unity.Profiling;
using UnityEngine;

/// <summary>選曲中は初回再生を再試行し、途切れたループ曲の再生も再試行します。</summary>
internal sealed class BgmPlayback
{
	private const double m_RetrySeconds = 0.5;
	private static readonly ProfilerMarker m_PlayMarker = new ProfilerMarker("Sound.Bgm.Play");
	private SoundData m_Requested;
	private SoundData m_Started;
	private SoundHandle m_Current;
	private SoundHandle m_Previous;
	private double m_NextCheck;

	internal SoundHandle Current => m_Current;
	internal SoundData StartedTrack => m_Started;

	internal void Select(SoundData track, SoundManager manager)
	{
		if (track == m_Requested) return;
		if (track == null)
		{
			Stop(manager, true);
			return;
		}
		m_Requested = track;
		m_NextCheck = 0d;
	}

	internal void Ensure(ref SoundManager manager, Transform origin, float volumeScale = 1f, bool waitForLoad = false)
	{
		if (m_Requested == null || AudioListener.pause || Time.unscaledTimeAsDouble < m_NextCheck) return;
		m_NextCheck = Time.unscaledTimeAsDouble + m_RetrySeconds;
		if (manager == null) manager = GameSoundBank.GetOrCreateManager();
		if (manager == null || !manager.isActiveAndEnabled) return;
		// 一時停止中も貸し出しは有効です。単発指定の曲は自然終了後に繰り返しません。
		if (m_Started == m_Requested && (manager.IsActive(m_Current) || !m_Requested.Loop)) return;
		if (!m_Requested.TryValidate(out _) ||
			(m_Requested.Position != ESoundPosition.TwoDimensional && !m_Requested.TryValidateSpatial(out _))) return;
		if (waitForLoad && IsWaitingForLoad(m_Requested)) return;
		SoundHandle handle;
		using (m_PlayMarker.Auto())
		{
			handle = manager.PlayBgm(m_Requested, origin != null ? origin : manager.transform, volumeScale);
		}
		if (!handle.IsValid) return;
		m_Previous = m_Current;
		m_Current = handle;
		m_Started = m_Requested;
	}

	private static bool IsWaitingForLoad(SoundData track)
	{
		for (int i = 0; i < track.ClipCount; i++)
		{
			AudioClip clip = track.GetClip(i);
			if (clip != null && (clip.loadState == AudioDataLoadState.Loading || clip.loadState == AudioDataLoadState.Failed)) return true;
		}
		return false;
	}

	internal void SetVolume(SoundManager manager, float scale)
	{
		if (manager == null) return;
		manager.SetVolume(m_Current, scale);
		manager.SetVolume(m_Previous, scale);
	}

	internal void Stop(SoundManager manager, bool fade)
	{
		if (fade && m_Requested == null) return;
		m_Requested = null;
		m_Started = null;
		if (manager != null)
		{
			manager.Stop(m_Previous);
			if (fade) manager.FadeOut(m_Current);
			else manager.Stop(m_Current);
		}
		m_Previous = default;
		if (!fade) m_Current = default;
	}
}
