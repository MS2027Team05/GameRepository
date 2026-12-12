using SoundSystem;
using Unity.Profiling;
using UnityEngine;

/// <summary>試合の開始・ゴール・ボールの移動を、各端末の音に結び付けます。</summary>
/// <remarks>試合開始は同期済みの状態変化、ゴールは既存の得点通知を使います。
/// 音のための追加RPCは送りません。試合を離れると、この試合の音を停止します。</remarks>
[DisallowMultipleComponent]
public sealed class MatchSoundController : MonoBehaviour
{
	[Tooltip("音源プール設定を割り当てたSoundManagerプレハブです。共通の再生窓口がない場合だけ生成します。")]
	[SerializeField] private SoundManager m_ManagerPrefab;
	[Tooltip("プレー中に流す曲です。Clipが空の場合は効果音だけで試せます。")]
	[SerializeField] private SoundData m_MatchMusic;
	[Tooltip("試合曲の切り替えと初回カウントダウンの音量設定です。未設定なら従来の試合曲を使います。")]
	[SerializeField] private MatchMusicSettings m_MusicSettings;

	private MatchManager m_Match;
	private BallController m_Ball;
	private SoundManager m_Manager;
	private SoundHandle m_StartHandle;
	private SoundHandle m_GoalHandle;
	private SoundHandle m_BallHandle;
	private SoundHandle m_WindHandle;
	private Transform m_WindTarget;
	private Vector3 m_LastWindPosition;
	private float m_WindGain;
	private double m_NextWindAttempt;
	private const double m_WindRetrySeconds = 0.25;
	private SoundHandle m_CountdownHandle;
	private int m_LastCountdown = -1;
	private readonly MatchMusicController m_Music = new MatchMusicController();
	private bool m_Playing;
	private static readonly ProfilerMarker m_StartSeMarker = new ProfilerMarker("Sound.Match.StartSE");

	private void Awake()
	{
		m_Manager = GameSoundBank.GetOrCreateManager(m_ManagerPrefab);
	}

	/// <summary>ネットワーク参加後に現在の試合へ接続します。途中参加時はループ音だけを復元します。</summary>
	internal void Bind(MatchManager match, BallController ball)
	{
		Unbind();
		m_Match = match;
		m_Ball = ball;
		m_Match.MatchStateChanged += HandleState;
		m_Match.GoalScored += HandleGoal;
		AudioPreloader.PrepareGameSounds();
		m_Music.Prepare(m_MusicSettings, m_MatchMusic);
		ApplyState(m_Match.MatchState, false);
	}

	internal bool HasPendingAudioPreload => GameSoundBank.HasPendingPreload ||
		MatchMusicController.HasPendingPreload(m_MusicSettings, m_MatchMusic);

	private void HandleState(MatchManager.EMatchState state) => ApplyState(state, true);

	private void ApplyState(MatchManager.EMatchState state, bool playCue)
	{
		m_Music.HandleState(state, m_Match, m_MusicSettings, m_MatchMusic, m_Manager);
		m_Music.Update(m_Match, m_MusicSettings, m_MatchMusic, ref m_Manager, transform);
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
				StartPlaying(playCue);
			}
		}
		else
		{
			if (m_Playing)
			{
				m_Playing = false;
				m_Manager?.FadeOut(m_BallHandle);
				SetWindTarget(null);
			}
		}
	}

	private void StartPlaying(bool playCue)
	{
		m_Playing = true;
		using (m_StartSeMarker.Auto())
		{
			if (playCue)
			{
				PreviewStart();
			}
			if (m_Ball != null) m_BallHandle = GameSoundBank.Play(EGameSound.BallLoop, m_Ball.VisualTransform);
		}
	}

	private void Update()
	{
		UpdateCountdownAudio();
		m_Music.Update(m_Match, m_MusicSettings, m_MatchMusic, ref m_Manager, transform);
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

	internal void StartReplayMusic() => m_Music.BeginReplay(m_Manager);

	internal void UpdateReplayMusic(float elapsed, float duration, float speed) => m_Music.UpdateReplay(elapsed, duration, speed, m_Manager);

	internal void StopReplayMusic() => m_Music.EndReplay(m_Manager);

	/// <summary>描画位置が更新されたボールの移動距離から、この端末での風音の強さを求めます。</summary>
	private void LateUpdate()
	{
		if (!m_Playing || ReplayPlayer.IsReplayActive) return;
		Transform actor = m_Ball != null && m_Ball.IsShotInFlight ? m_Ball.VisualTransform : null;
		float speed = actor != null && actor == m_WindTarget && Time.deltaTime > 0f
			? Vector3.Distance(actor.position, m_LastWindPosition) / Time.deltaTime : 0f;
		SetWindTarget(actor, speed);
	}

	internal SoundHandle StartReplayLoop(Transform actor)
	{
		if (m_Manager == null) return default;
		m_Manager.Stop(m_BallHandle);
		return GameSoundBank.Play(EGameSound.BallLoop, actor);
	}

	/// <summary>飛行中のボールを追跡し、試合とリプレイに同じ風音を適用します。</summary>
	/// <remarks>音源が満杯なら再試行し、未割り当てや再生対象外の音は次の飛行まで待ちます。</remarks>
	internal void SetWindTarget(Transform actor, float speed = 0f)
	{
		if (!ReferenceEquals(m_WindTarget, actor))
		{
			m_Manager?.Stop(m_WindHandle);
			m_WindTarget = actor;
			m_WindGain = 0f;
			m_WindHandle = default;
			m_NextWindAttempt = 0d;
		}
		if (actor == null || m_Manager == null) return;
		m_LastWindPosition = actor.position;
		if (!m_Manager.IsActive(m_WindHandle))
		{
			double now = Time.unscaledTimeAsDouble;
			if (now < m_NextWindAttempt) return;
			m_WindHandle = GameSoundBank.Play(EGameSound.BallWind, actor, null, 0f, out bool retry);
			m_NextWindAttempt = m_WindHandle.IsValid || retry ? now + m_WindRetrySeconds : double.PositiveInfinity;
			if (!m_WindHandle.IsValid) return;
		}
		float gain = GameSoundBank.WindGain(speed);
		// ネットワーク補間や物理更新の間隔による細かい音量の揺れをならします。
		m_WindGain = Mathf.Lerp(m_WindGain, gain, 1f - Mathf.Exp(-Time.deltaTime / 0.08f));
		m_Manager.SetVolume(m_WindHandle, m_WindGain);
	}

	internal SoundHandle PlayReplayGoal() => m_Manager != null ? GameSoundBank.Play(EGameSound.Goal, transform) : default;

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
			m_StartHandle = GameSoundBank.Play(EGameSound.MatchStart, transform);
		}
	}

	[ContextMenu("サウンド確認/ゴール音を試聴 (Play Mode)")]
	private void PreviewGoal()
	{
		if (Application.isPlaying && m_Manager != null)
		{
			m_Manager.Stop(m_GoalHandle);
			m_GoalHandle = GameSoundBank.Play(EGameSound.Goal, m_Ball != null ? m_Ball.VisualTransform : transform);
		}
	}

	/// <summary>通知の購読を解除し、切断やシーン移動後に音を持ち越さないようにします。</summary>
	internal void Unbind()
	{
		if (m_Match != null)
		{
			m_Match.MatchStateChanged -= HandleState;
			m_Match.GoalScored -= HandleGoal;
		}
		m_Playing = false;
		m_Music.Stop(m_Manager, true);
		m_Manager?.Stop(m_BallHandle);
		SetWindTarget(null);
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
