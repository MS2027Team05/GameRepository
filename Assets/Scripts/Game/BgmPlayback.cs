using SoundSystem;
using Unity.Profiling;
using UnityEngine;

/// <summary>選曲中は初回再生を再試行し、途切れたループ曲の再生も再試行します。</summary>
internal sealed class BgmPlayback
{
	private const double m_RetrySeconds = 0.5;
	private const int m_MaxLoadRetries = 2;
	private static readonly ProfilerMarker m_PlayMarker = new ProfilerMarker("Sound.Bgm.Play");
	private SoundData m_Requested;
	private SoundData m_Started;
	private SoundHandle m_Current;
	private SoundHandle m_Previous;
	private double m_NextCheck;
	private int m_LoadRetryCount;
	private bool m_LoadAbandoned;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
	private AudioClip m_LoadWaitClip;
	private AudioDataLoadState m_LoadWaitState;
#endif

	internal SoundHandle Current => m_Current;
	internal SoundData StartedTrack => m_Started;

	internal void Select(SoundData track, SoundManager manager)
	{
		if (track == m_Requested) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		EndLoadWait("選曲変更によりロード待ち終了");
#endif
		if (track == null)
		{
			Stop(manager, true);
			return;
		}
		m_Requested = track;
		m_NextCheck = 0d;
		ResetLoadRetry();
	}

	internal void Ensure(ref SoundManager manager, Transform origin, float volumeScale = 1f, bool waitForLoad = false)
	{
		if (MenuButtonSound.IsMusicTransitionPending) return;
		if (m_Requested == null || AudioListener.pause || Time.unscaledTimeAsDouble < m_NextCheck) return;
		m_NextCheck = Time.unscaledTimeAsDouble + m_RetrySeconds;
		if (manager == null) manager = GameSoundBank.GetOrCreateManager();
		if (manager == null || !manager.isActiveAndEnabled) return;
		// 一時停止中も貸し出しは有効です。単発指定の曲は自然終了後に繰り返しません。
		if (m_Started == m_Requested && (manager.IsActive(m_Current) || !m_Requested.Loop)) return;
		if (!m_Requested.TryValidate(out _) ||
			(m_Requested.Position != ESoundPosition.TwoDimensional && !m_Requested.TryValidateSpatial(out _))) return;
		if (waitForLoad && !CanPlayLoadedTrack()) return;
		SoundManager.ReportBgmDebug(m_Requested.GetClip(0), "再生要求(候補)");
		SoundHandle handle;
		using (m_PlayMarker.Auto())
		{
			handle = manager.PlayBgm(m_Requested, origin != null ? origin : manager.transform, volumeScale);
		}
		if (!handle.IsValid) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		if (manager.TryReadPlayback(handle, out AudioClip actualClip, out _, out _))
			SoundManager.ReportBgmDebug(actualClip, "再生開始");
#endif
		m_Previous = m_Current;
		m_Current = handle;
		m_Started = m_Requested;
	}

	// 事前ロードが失敗した場合だけ、再生要求単位で有限回の再試行を行います。
	private bool CanPlayLoadedTrack()
	{
		if (m_LoadAbandoned) return false;

		AudioClip blockingClip = FindBlockingClip(m_Requested);
		if (blockingClip == null)
		{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
			EndLoadWait("BGM再生待ち解除");
#endif
			m_LoadRetryCount = 0;
			return true;
		}

		AudioDataLoadState state = blockingClip.loadState;
		if (state == AudioDataLoadState.Loading)
		{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
			if (m_LoadWaitClip != blockingClip || m_LoadWaitState != state)
			{
				EndLoadWait("ロード待ち対象・状態変更");
				m_LoadWaitClip = blockingClip;
				m_LoadWaitState = state;
				SoundManager.ReportBgmDebug(blockingClip, "BGM再生待ち開始 (Loading)", SoundManager.EBgmDebugCategory.Waiting);
			}
#endif
			return false;
		}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
		EndLoadWait("BGMロード再試行または中止");
#endif
		if (m_LoadRetryCount >= m_MaxLoadRetries)
		{
			m_LoadAbandoned = true;
			Debug.LogWarning($"[BgmPlayback] BGMのロードに失敗したため再生を中止します: {blockingClip.name}", blockingClip);
			SoundManager.ReportBgmDebug(blockingClip, "BGMロード再試行上限・再生中止", SoundManager.EBgmDebugCategory.Waiting);
			return false;
		}

		++m_LoadRetryCount;
		SoundManager.ReportBgmDebug(blockingClip, $"BGMロード再試行 ({m_LoadRetryCount}/{m_MaxLoadRetries})", SoundManager.EBgmDebugCategory.Waiting);
		// 受付の成否にかかわらず、次回の再生確認でロード状態を判定します。
		if (!blockingClip.LoadAudioData())
		{
			SoundManager.ReportBgmDebug(blockingClip, "BGMロード再試行の受付失敗", SoundManager.EBgmDebugCategory.Waiting);
		}
		return false;
	}

	private void ResetLoadRetry()
	{
		m_LoadRetryCount = 0;
		m_LoadAbandoned = false;
	}

	private static AudioClip FindBlockingClip(SoundData track)
	{
		for (int i = 0; i < track.ClipCount; i++)
		{
			AudioClip clip = track.GetClip(i);
			if (clip != null && clip.loadState != AudioDataLoadState.Loaded) return clip;
		}
		return null;
	}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
	private void EndLoadWait(string reason)
	{
		if (m_LoadWaitClip != null)
			SoundManager.ReportBgmDebug(m_LoadWaitClip, reason, SoundManager.EBgmDebugCategory.Waiting);
		m_LoadWaitClip = null;
	}
#endif

	internal void SetVolume(SoundManager manager, float scale)
	{
		if (manager == null) return;
		manager.SetVolume(m_Current, scale);
		manager.SetVolume(m_Previous, scale);
	}

	internal void Stop(SoundManager manager, bool fade)
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		EndLoadWait("停止によりロード待ち終了");
#endif
		if (fade && m_Requested == null) return;
		m_Requested = null;
		m_Started = null;
		ResetLoadRetry();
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
