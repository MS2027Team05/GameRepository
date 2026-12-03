using SoundSystem;
using UnityEngine;

/// <summary>試合の開始・ゴール・ボールの移動を、各端末の音に結び付けます。</summary>
/// <remarks>試合開始は同期済みの状態変化、ゴールは既存の得点通知を使います。
/// 音のための追加RPCは送りません。試合を離れると、この試合の音を停止します。</remarks>
[DisallowMultipleComponent]
public sealed class MatchSoundController : MonoBehaviour
{
	[Tooltip("音源プール設定を割り当てたSoundManagerプレハブです。共通の再生窓口がない場合だけ生成します。")]
	[SerializeField] private SoundManager m_ManagerPrefab;
	[Tooltip("試合開始と得点後の再開時に、各端末で1回鳴らす合図です。")]
	[SerializeField] private SoundData m_StartSound;
	[Tooltip("ゴールが確定したときに各端末で鳴らす2Dの通知音です。")]
	[SerializeField] private SoundData m_GoalSound;
	[Tooltip("プレー中にボールの描画位置から繰り返し鳴る3D音です。")]
	[SerializeField] private SoundData m_BallLoop;
	[Tooltip("プレー中に流す曲です。Clipが空の場合は効果音だけで試せます。")]
	[SerializeField] private SoundData m_MatchMusic;
	[Tooltip("試合時間に応じて切り替える曲と再開条件です。未設定なら従来の試合曲を使います。")]
	[SerializeField] private MatchMusicSettings m_MusicSettings;

	private MatchManager m_Match;
	private BallController m_Ball;
	private SoundManager m_Manager;
	private SoundHandle m_StartHandle;
	private SoundHandle m_GoalHandle;
	private SoundHandle m_BallHandle;
	private SoundHandle m_ReplayMusicHandle;
	private SoundHandle m_CountdownHandle;
	private int m_LastCountdown = -1;
	private readonly MatchMusicController m_Music = new MatchMusicController();
	private bool m_Playing;
	private MatchMusicSettings m_LastMusicSettings;
	private int m_MusicRevision;

	private void Awake()
	{
		m_Manager = SoundManager.Instance;
		if (m_Manager == null && m_ManagerPrefab != null)
		{
			m_Manager = Instantiate(m_ManagerPrefab);
		}
	}

	/// <summary>ネットワーク参加後に現在の試合へ接続します。途中参加時はループ音だけを復元します。</summary>
	internal void Bind(MatchManager match, BallController ball)
	{
		Unbind();
		m_Match = match;
		m_Ball = ball;
		m_Match.MatchStateChanged += HandleState;
		m_Match.GoalScored += HandleGoal;
		m_Match.RemainingTimeChanged += RefreshMusic;
		if (m_Match.MatchState == MatchManager.EMatchState.Playing)
		{
			StartPlaying(false);
		}
	}

	private void HandleState(MatchManager.EMatchState state)
	{
		if (state != MatchManager.EMatchState.Countdown)
		{
			m_LastCountdown = -1;
			m_Manager?.Stop(m_CountdownHandle);
			m_CountdownHandle = default;
		}
		if (state == MatchManager.EMatchState.Playing)
		{
			if (!m_Playing)
			{
				StartPlaying(true);
			}
		}
		else if (m_Playing)
		{
			StopLoops(true);
		}
	}

	private void StartPlaying(bool playCue)
	{
		m_Playing = true;
		if (m_Manager == null)
		{
			return;
		}
		if (playCue)
		{
			PreviewStart();
		}
		if (m_Ball != null)
		{
			m_BallHandle = m_Manager.Play(m_BallLoop, m_Ball.VisualTransform);
		}
		RefreshMusic(m_Match.RemainingTimeSeconds);
	}

	private void RefreshMusic(int remaining)
	{
		if (!m_Playing) return;
		m_LastMusicSettings = m_MusicSettings;
		m_MusicRevision = m_MusicSettings != null ? m_MusicSettings.Revision : 0;
		m_Music.Refresh(m_Match, remaining, m_MusicSettings, m_MatchMusic, m_Manager, transform);
	}

	private void Update()
	{
		UpdateCountdownAudio();
		// 試合時計を止めるデバッグ設定でも再開曲の終了時刻を検出します。
		if (m_Playing && (m_Music.WaitingForRestartEnd || m_LastMusicSettings != m_MusicSettings ||
			(m_MusicSettings != null && m_MusicRevision != m_MusicSettings.Revision)))
		{
			RefreshMusic(m_Match.RemainingTimeSeconds);
		}
	}

	private void UpdateCountdownAudio()
	{
		if (m_Match == null || m_Match.MatchState != MatchManager.EMatchState.Countdown)
		{
			m_LastCountdown = -1;
			return;
		}
		int remaining = m_Match.CountdownRemainingSeconds;
		if (remaining <= 0 || remaining == m_LastCountdown) return;
		m_LastCountdown = remaining;
		m_Manager?.Stop(m_CountdownHandle);
		m_CountdownHandle = GameSoundBank.Play(EGameSound.Countdown, transform);
	}

	internal void StartReplayMusic()
	{
		if (m_Manager == null || m_MusicSettings == null || m_MusicSettings.ReplayTrack == null) return;
		StopReplayMusic(false);
		m_ReplayMusicHandle = m_Manager.PlayBgm(m_MusicSettings.ReplayTrack, transform);
	}

	internal void StopReplayMusic(bool fade)
	{
		if (m_Manager == null) return;
		if (fade) m_Manager.FadeOut(m_ReplayMusicHandle);
		else
		{
			m_Manager.Stop(m_ReplayMusicHandle);
			m_ReplayMusicHandle = default;
		}
	}

	internal SoundHandle StartReplayLoop(Transform actor)
	{
		if (m_Manager == null) return default;
		m_Manager.Stop(m_BallHandle);
		return m_Manager.Play(m_BallLoop, actor);
	}

	internal SoundHandle PlayReplayGoal() => m_Manager != null ? m_Manager.Play(m_GoalSound, transform) : default;

	private void HandleGoal(ETeamType team)
	{
		PreviewGoal();
	}

	[ContextMenu("サウンド確認/開始音を試聴 (Play Mode)")]
	private void PreviewStart()
	{
		if (Application.isPlaying && m_Manager != null)
		{
			m_Manager.Stop(m_StartHandle);
			m_StartHandle = m_Manager.Play(m_StartSound, transform);
		}
	}

	[ContextMenu("サウンド確認/ゴール音を試聴 (Play Mode)")]
	private void PreviewGoal()
	{
		if (Application.isPlaying && m_Manager != null)
		{
			m_Manager.Stop(m_GoalHandle);
			m_GoalHandle = m_Manager.Play(m_GoalSound, m_Ball != null ? m_Ball.VisualTransform : transform);
		}
	}

	private void StopLoops(bool fade)
	{
		m_Playing = false;
		m_Music.Stop(m_Manager, fade);
		if (m_Manager != null)
		{
			if (fade)
			{
				m_Manager.FadeOut(m_BallHandle);
			}
			else
			{
				m_Manager.Stop(m_BallHandle);
			}
		}
	}

	/// <summary>通知の購読を解除し、切断やシーン移動後に音を持ち越さないようにします。</summary>
	internal void Unbind()
	{
		if (m_Match != null)
		{
			m_Match.MatchStateChanged -= HandleState;
			m_Match.GoalScored -= HandleGoal;
			m_Match.RemainingTimeChanged -= RefreshMusic;
		}
		StopLoops(false);
		StopReplayMusic(false);
		m_Manager?.Stop(m_CountdownHandle);
		m_CountdownHandle = default;
		m_LastCountdown = -1;
		if (m_Manager != null)
		{
			m_Manager.Stop(m_StartHandle);
			m_Manager.Stop(m_GoalHandle);
		}
		m_Match = null;
		m_Ball = null;
	}

	private void OnDestroy()
	{
		Unbind();
	}
}
