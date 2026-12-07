using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 地上移動状態を他端末へ同期し、移動状態とボール所持状態をAnimatorへ反映するコンポーネント。
/// </summary>
public sealed partial class PlayerAnimationController : NetworkBehaviour
{
	private static readonly int m_IsMovingHash = Animator.StringToHash("IsMoving");
	private static readonly int m_HasBallHash = Animator.StringToHash("HasBall");

	private IBallCarrier m_BallCarrier;

	[Header("参照")]
	[SerializeField] private Animator[] m_Animators;
	[Tooltip("男女それぞれのテンタクル用Animatorです。表示中のモデルを特殊移動と連動させます。")]
	[SerializeField] private Animator[] m_TentacleAnimators;
	[SerializeField] private PlayerSurfaceMover m_SurfaceMover;
	[SerializeField] private PlayerController m_PlayerController;

	[Header("移動判定")]
	[SerializeField] private float m_MoveSpeedThreshold;

	private readonly NetworkVariable<bool> m_IsMoving = new NetworkVariable<bool>(
		false,
		NetworkVariableReadPermission.Everyone,
		NetworkVariableWritePermission.Owner);
	private bool m_LocalIsMoving;

	/// <summary>
	/// 現在の歩行アニメーション状態を取得します。
	/// </summary>
	public bool IsMoving => IsSpawned ? m_IsMoving.Value : m_LocalIsMoving;

	private void Awake()
	{
		m_BallCarrier = GetComponent<IBallCarrier>();
		InitializeSpecialMoveAnimation();
		InitializeThrowAnimation();
		InitializeRespawnAnimation();
		InitializeAcquisitionAnimation();
		InitializeStunAnimation();
		InitializeLandingAnimation();

		if (m_SurfaceMover == null)
		{
			m_SurfaceMover = GetComponent<PlayerSurfaceMover>();
		}

		if (m_PlayerController == null)
		{
			m_PlayerController = GetComponent<PlayerController>();
		}
	}

	public override void OnNetworkSpawn()
	{
		m_ThrowState.OnValueChanged += HandleThrowChanged;
		m_SpecialMoveState.OnValueChanged += HandleSpecialMoveChanged;
		m_IsMoving.OnValueChanged += HandleMovingChanged;
		m_RespawnState.OnValueChanged += HandleRespawnChanged;
		m_AcquisitionState.OnValueChanged += HandleAcquisitionChanged;
		m_StunState.OnValueChanged += HandleStunChanged;
		m_LocalRespawnState = m_RespawnState.Value;
		ApplyMovingState(m_IsMoving.Value);
		ApplyBallState();
		ApplySpecialMoveState(m_SpecialMoveState.Value);
		ApplyThrowState(m_ThrowState.Value);
		ApplyAcquisitionState(m_AcquisitionState.Value);
		ApplyStunState(m_StunState.Value);
		if (IsWithinRespawnDuration) ApplyRespawnState(m_LocalRespawnState);
	}

	private void Update()
	{
		UpdateRespawnAnimation();
		UpdateStunAnimation();
		// 所持情報は既存のボール同期から各端末へ反映されるため、所有者以外も更新する。
		ApplyBallState();
		UpdateThrowAnimation();
		UpdateAcquisitionAnimation();

		if (m_SurfaceMover == null || m_PlayerController == null)
		{
			return;
		}

		bool shouldMove =
			!IsRespawning &&
			!IsLandingRecovery &&
			m_PlayerController.IsMatchActionEnabled &&
			m_PlayerController.IsIdle &&
			m_SurfaceMover.CurrentPlaneSpeed > m_MoveSpeedThreshold;

		// NetworkObjectとしてスポーンしていない単体テスト時は、Animatorのみ直接更新する。
		if (!IsSpawned)
		{
			m_LocalIsMoving = shouldMove;
			ApplyMovingState(shouldMove);
			return;
		}

		// 移動判定とNetworkVariableへの書き込みは所有者だけが行う。
		if (!IsOwner || m_IsMoving.Value == shouldMove)
		{
			return;
		}

		m_IsMoving.Value = shouldMove;
	}

	public override void OnNetworkDespawn()
	{
		m_ThrowState.OnValueChanged -= HandleThrowChanged;
		ResetLocalThrowAnimation();
		m_SpecialMoveState.OnValueChanged -= HandleSpecialMoveChanged;
		m_IsMoving.OnValueChanged -= HandleMovingChanged;
		m_RespawnState.OnValueChanged -= HandleRespawnChanged;
		m_AcquisitionState.OnValueChanged -= HandleAcquisitionChanged;
		ResetLocalAcquisitionAnimation();
		m_StunState.OnValueChanged -= HandleStunChanged;
		ResetLocalStunAnimation();
		m_LocalSpecialMoveState = default;
		RefreshLandingRecoveryState();
		IsRespawning = false;
		m_LocalRespawnState = default;
	}

	private void ResetAnimators()
	{
		ResetLocalThrowAnimation();
		if (m_TentacleAnimators != null)
		{
			foreach (Animator animator in m_TentacleAnimators)
			{
				if (animator == null || animator.runtimeAnimatorController == null) continue;
				animator.Rebind();
				if (animator.isActiveAndEnabled)
				{
					animator.Update(0f);
				}
			}
		}
		if (m_Animators == null) return;
		foreach (Animator animator in m_Animators)
		{
			if (animator == null || animator.runtimeAnimatorController == null) continue;
			animator.Rebind();
			if (animator.isActiveAndEnabled)
			{
				animator.SetBool(m_IsMovingHash, false);
				animator.SetBool(m_HasBallHash, m_BallCarrier != null && m_BallCarrier.HasBall);
				animator.Update(0f);
			}
		}
	}

	private void HandleMovingChanged(bool previousValue, bool newValue)
	{
		ApplyMovingState(newValue);
	}

	private void ApplyBallState()
	{
		if (m_Animators == null)
		{
			return;
		}

		bool hasBall = m_BallCarrier != null && m_BallCarrier.HasBall;
		foreach (Animator animator in m_Animators)
		{
			if (IsAnimatorActive(animator))
			{
				animator.SetBool(m_HasBallHash, hasBall);
			}
		}
	}

	private void ApplyMovingState(bool isMoving)
	{
		if (IsRespawning) isMoving = false;
		if (m_Animators == null)
		{
			return;
		}

		foreach (Animator animator in m_Animators)
		{
			if (IsAnimatorActive(animator))
			{
				animator.SetBool(m_IsMovingHash, isMoving);
			}
		}
	}
}
