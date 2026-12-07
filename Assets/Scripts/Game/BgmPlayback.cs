using SoundSystem;
using UnityEngine;

/// <summary>選曲中だけ音源の貸し出し状態を確認し、失われたループ曲の再生を再試行します。</summary>
internal sealed class BgmPlayback
{
	private const double m_RetrySeconds = 0.5;
	private SoundData m_Requested;
	private SoundData m_Started;
	private SoundHandle m_Current;
	private SoundHandle m_Previous;
	private double m_NextCheck;

	internal SoundHandle Current => m_Current;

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

	internal void Ensure(ref SoundManager manager, Transform origin)
	{
		if (m_Requested == null || AudioListener.pause || Time.unscaledTimeAsDouble < m_NextCheck) return;
		m_NextCheck = Time.unscaledTimeAsDouble + m_RetrySeconds;
		if (manager == null) manager = GameSoundBank.GetOrCreateManager();
		if (manager == null || !manager.isActiveAndEnabled) return;
		// 一時停止中も貸し出しは有効です。単発指定の曲は自然終了後に繰り返しません。
		if (m_Started == m_Requested && (manager.IsActive(m_Current) || !m_Requested.Loop)) return;
		if (!m_Requested.TryValidate(out _) ||
			(m_Requested.Position != ESoundPosition.TwoDimensional && !m_Requested.TryValidateSpatial(out _))) return;
		var handle = manager.PlayBgm(m_Requested, origin != null ? origin : manager.transform);
		if (!handle.IsValid) return;
		m_Previous = m_Current;
		m_Current = handle;
		m_Started = m_Requested;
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
