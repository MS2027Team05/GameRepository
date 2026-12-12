using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 取得経路と引き寄せ予約をサーバーで管理し、Ownerへ再生段階を通知します。
/// </summary>
public partial class PlayerBallCarrier
{
	[Tooltip("ボール引き寄せ中に表示するUltra_Get_Chainです。特殊移動用とは別のインスタンスを指定します。")]
	[SerializeField] private BezierChainEffect m_PullChainEffect;
	private BallController m_PullEffectBall;
	private PlayerChainStartAnchors m_PullChainStartAnchors;

	/// <summary>同期済みの引き寄せ状態に従い、ボールの描画位置へ電撃を接続します。</summary>
	public void UpdatePullChainEffect(BallController ball)
	{
		if (ball == null) return;
		m_PullEffectBall = ball;
		m_PullChainEffect?.Show(m_PullChainStartAnchors != null ? m_PullChainStartAnchors.TentacleStartPoint : transform, ball.VisualTransform.position);
	}

	/// <summary>対象の引き寄せが終了した場合だけ表示を解除します。</summary>
	public void StopPullChainEffect(BallController ball)
	{
		if (m_PullEffectBall != ball) return;
		m_PullEffectBall = null;
		m_PullChainEffect?.Hide();
	}

	private PlayerAnimationController m_AcquisitionAnimation;
	private ElectricAction m_AcquisitionElectric;
	private BallController m_ServerPullBall;
	private uint m_ServerAcquisitionGeneration;
	private uint m_ClientAcquisitionGeneration;
	private uint m_ServerElectricVersion;
	private uint m_ServerPullElectricVersion;
	private uint m_CancelledElectricVersion;
	public bool HasPullReservation => m_ServerPullBall != null;
	public BallAcquisitionAnimationSettings AcquisitionSettings => m_AcquisitionAnimation != null ? m_AcquisitionAnimation.AcquisitionSettings : null;

	private void InitializeAcquisitionCarrier()
	{
		m_PullChainStartAnchors = GetComponent<PlayerChainStartAnchors>();
		m_AcquisitionAnimation = GetComponent<PlayerAnimationController>();
		m_AcquisitionElectric = GetComponent<ElectricAction>();
	}

	public bool CanPickUpBallServer()
	{
		return !HasBall && !HasPullReservation && m_AcquisitionAnimation != null &&
			!m_AcquisitionAnimation.IsRespawning && !m_AcquisitionAnimation.IsAcquisitionBusy;
	}

	public bool PrepareElectricRequestServer(uint version)
	{
		if (!IsServer || version <= m_CancelledElectricVersion || HasBall || HasPullReservation ||
			m_AcquisitionAnimation == null || m_AcquisitionAnimation.IsRespawning) return false;
		m_ServerElectricVersion = version;
		return true;
	}

	public bool CanBeginPullServer()
	{
		return !HasBall && !HasPullReservation && AcquisitionSettings != null && AcquisitionSettings.IsConfigured &&
			m_AcquisitionAnimation != null && !m_AcquisitionAnimation.IsRespawning;
	}

	public void NotifyContactAcquiredServer(bool flying)
	{
		if (!IsServer || !IsSpawned) return;
		m_ServerAcquisitionGeneration++;
		ApplyAcquisitionStageOwnerRpc(flying ? EBallAcquisitionPhase.Catch : EBallAcquisitionPhase.LiftUp,
			NetworkManager.ServerTime.Time, m_ServerAcquisitionGeneration, false, 0);
	}

	public void BeginPullServer(BallController ball, double startedAt)
	{
		m_ServerPullBall = ball;
		m_ServerPullElectricVersion = m_ServerElectricVersion;
		m_ServerAcquisitionGeneration++;
		SendPullStage(EBallAcquisitionPhase.Running, startedAt);
	}

	public bool IsPullReservationValid(BallController ball)
	{
		return m_ServerPullBall == ball && m_AcquisitionAnimation != null && !m_AcquisitionAnimation.IsRespawning &&
			(m_PlayerController == null || !m_PlayerController.IsStunned);
	}

	public void NotifyPullContainServer(double startedAt) => SendPullStage(EBallAcquisitionPhase.Contain, startedAt);

	public void NotifyPullCatchServer(double startedAt)
	{
		SendPullStage(EBallAcquisitionPhase.Catch, startedAt);
		m_ServerPullBall = null;
	}

	public void NotifyPullCancelledServer(BallController ball)
	{
		if (m_ServerPullBall != ball) return;
		SendPullStage(EBallAcquisitionPhase.None, NetworkManager.ServerTime.Time);
		m_ServerPullBall = null;
	}

	private void SendPullStage(EBallAcquisitionPhase phase, double startedAt)
	{
		if (!IsServer || !IsSpawned) return;
		ApplyAcquisitionStageOwnerRpc(phase, startedAt, m_ServerAcquisitionGeneration, true, m_ServerPullElectricVersion);
	}

	[Rpc(SendTo.Owner)]
	private void ApplyAcquisitionStageOwnerRpc(EBallAcquisitionPhase phase, double startedAt, uint generation, bool pull, uint electricVersion)
	{
		if (generation < m_ClientAcquisitionGeneration || m_AcquisitionAnimation == null) return;
		if (pull && (m_AcquisitionElectric == null || electricVersion != m_AcquisitionElectric.ElectricRequestVersion)) return;
		m_ClientAcquisitionGeneration = generation;
		if (!pull && phase != EBallAcquisitionPhase.None) m_PlayerController?.PrepareForBallAcquisition();
		m_AcquisitionAnimation.PlayAcquisitionStage(phase, startedAt);
	}

	public void SamplePullPose(EBallAcquisitionPhase phase, double startedAt)
	{
		m_AcquisitionAnimation?.SampleServerPullPose(phase, startedAt);
	}

	public void CancelAcquisition()
	{
		if (IsSpawned && IsOwner && m_AcquisitionAnimation != null && m_AcquisitionAnimation.IsAcquisitionActive)
		{
			uint version = m_AcquisitionElectric != null ? m_AcquisitionElectric.ElectricRequestVersion : 0;
			if (IsServer) CancelPullServer(version);
			else CancelPullServerRpc(version);
		}
		m_AcquisitionAnimation?.CancelAcquisitionAnimation();
	}

	[ServerRpc]
	private void CancelPullServerRpc(uint version) => CancelPullServer(version);

	private void CancelPullServer(uint version)
	{
		m_CancelledElectricVersion = System.Math.Max(m_CancelledElectricVersion, version);
		if (m_ServerPullBall != null && m_ServerPullElectricVersion <= version)
		{
			SendPullStage(EBallAcquisitionPhase.None, NetworkManager.ServerTime.Time);
			m_ServerPullBall = null;
		}
	}
}
