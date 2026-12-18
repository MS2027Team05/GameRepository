using UnityEngine;

/// <summary>
/// ボール未所持時の視認性向上のため、所持状態・引き寄せ・リスポーンに応じて描画ルート(VisualRoot)のスケールと直接拾得時の吸い込み演出を制御し、
/// あわせて物理用・センサー用SphereColliderのサイズを現在のスケール倍率へ同期します。
/// </summary>
[DefaultExecutionOrder(50)]
public sealed class BallVisualScaleController : MonoBehaviour
{
	private const float m_DefaultUnheldScaleMultiplier = 1.65f;
	private const float m_DefaultHeldScaleMultiplier = 1.0f;
	private const float m_DefaultExpandDuration = 0.24f;
	private const float m_DefaultMinDuration = 0.04f;
	private const float m_InstantSnapThreshold = 0.005f;
	private const float m_PullPhaseOneShrinkRatio = 0.35f;

	[Header("参照")]
	[SerializeField] private BallController m_BallController;

	[Header("スケール倍率設定")]
	[Tooltip("誰も保持していない状態での描画スケール倍率(1.5〜1.8倍を推奨)")]
	[SerializeField] private float m_UnheldScaleMultiplier;
	[Tooltip("プレイヤー保持中・所持アニメーション完了時の描画スケール倍率")]
	[SerializeField] private float m_HeldScaleMultiplier;

	[Header("補間時間設定(秒)")]
	[Tooltip("投球・解放時に未所持サイズへ拡大する補間時間")]
	[SerializeField] private float m_ExpandDuration;
	[Tooltip("直接拾得時に元の位置から手元へ吸い込みつつ縮小する補間時間(0で即座に1倍へスナップ)")]
	[SerializeField] private float m_ShrinkDuration;

	private float m_CurrentScale = 1.0f;
	private float m_TransitionStartScale = 1.0f;
	private float m_TargetScale = 1.0f;
	private float m_TransitionElapsed;
	private float m_TransitionDuration;
	private bool m_IsTransitioning;

	private bool m_IsDirectPickupBlending;
	private Vector3 m_DirectPickupStartWorldPos;
	private Quaternion m_DirectPickupStartWorldRot = Quaternion.identity;
	private float m_DirectPickupStartScale = 1.0f;
	private float m_DirectPickupElapsed;
	private float m_DirectPickupDuration;

	private bool m_HasLastVisualWorldPose;
	private Vector3 m_LastVisualWorldPosition;
	private Quaternion m_LastVisualWorldRotation = Quaternion.identity;

	private byte m_LastPullPhase;
	private float m_PullPhaseStartScale = 1.0f;
	private bool m_HasSyncedSpawnState;
	private bool m_LastHasHolder;

	private float UnheldScale => m_UnheldScaleMultiplier > 0.01f ? m_UnheldScaleMultiplier : m_DefaultUnheldScaleMultiplier;
	private float HeldScale => m_HeldScaleMultiplier > 0.01f ? m_HeldScaleMultiplier : m_DefaultHeldScaleMultiplier;
	private float ExpandDuration => m_ExpandDuration > 0.0f ? m_ExpandDuration : m_DefaultExpandDuration;
	private float ShrinkDuration => Mathf.Max(0.0f, m_ShrinkDuration);

	private void Awake()
	{
		if (m_BallController == null)
		{
			m_BallController = GetComponent<BallController>();
		}

		SnapScale(UnheldScale);
		ApplyScaleMultiplier();
	}

	private void OnEnable()
	{
		if (m_BallController != null)
		{
			m_BallController.HolderStateChangedClient += HandleHolderStateChanged;
			m_BallController.BallRespawnedClient += HandleBallRespawned;
		}
	}

	private void OnDisable()
	{
		if (m_BallController != null)
		{
			m_BallController.HolderStateChangedClient -= HandleHolderStateChanged;
			m_BallController.BallRespawnedClient -= HandleBallRespawned;
		}
	}

	private void LateUpdate()
	{
		if (m_BallController == null || m_BallController.HoldAttachment == null)
		{
			return;
		}

		if (!m_BallController.IsSpawned)
		{
			CancelDirectPickupBlend();
			SnapScale(UnheldScale);
			ApplyScaleMultiplier();
			CacheVisualWorldPose();
			return;
		}

		if (!m_HasSyncedSpawnState)
		{
			m_HasSyncedSpawnState = true;
			m_LastHasHolder = m_BallController.HasHolder;
			m_LastPullPhase = m_BallController.PullVisualPhase;
			CancelDirectPickupBlend();
			SnapScale(m_BallController.HasHolder ? HeldScale : UnheldScale);
			ApplyScaleMultiplier();
			CacheVisualWorldPose();
			return;
		}

		byte pullPhase = m_BallController.PullVisualPhase;
		if (pullPhase != m_LastPullPhase)
		{
			HandlePullPhaseTransition(m_LastPullPhase, pullPhase);
			m_LastPullPhase = pullPhase;
		}

		if (pullPhase > 0 && !m_BallController.HasHolder)
		{
			UpdatePullScale(pullPhase);
		}
		else if (m_IsDirectPickupBlending)
		{
			UpdateDirectPickupBlend();
		}
		else
		{
			UpdateTransitionScale();
		}

		ApplyScaleMultiplier();
		CacheVisualWorldPose();
	}

	private void HandleBallRespawned()
	{
		m_HasSyncedSpawnState = true;
		m_LastPullPhase = 0;
		m_LastHasHolder = false;
		CancelDirectPickupBlend();
		SnapScale(UnheldScale);
		ApplyScaleMultiplier();
		CacheVisualWorldPose();
	}

	private void HandleHolderStateChanged(bool hasHolder)
	{
		m_HasSyncedSpawnState = true;
		if (m_LastHasHolder == hasHolder)
		{
			return;
		}

		m_LastHasHolder = hasHolder;
		if (hasHolder)
		{
			StartDirectPickupBlend();
			return;
		}

		CancelDirectPickupBlend();

		// 電撃引き寄せが同フレームで始まっている場合はPull側でスケール制御するため、拡大を開始しない
		if (m_BallController != null && m_BallController.PullVisualPhase > 0)
		{
			return;
		}

		StartTransition(UnheldScale, ExpandDuration);
	}

	private void HandlePullPhaseTransition(byte previousPhase, byte currentPhase)
	{
		if (currentPhase == 1 || currentPhase == 2)
		{
			CancelDirectPickupBlend();
			m_IsTransitioning = false;
			m_PullPhaseStartScale = m_CurrentScale;
			return;
		}

		if (previousPhase > 0 && currentPhase == 0 && m_BallController != null)
		{
			if (m_BallController.HasHolder)
			{
				CancelDirectPickupBlend();
				SnapScale(HeldScale);
			}
			else
			{
				StartTransition(UnheldScale, ExpandDuration);
			}
		}
	}

	private void StartDirectPickupBlend()
	{
		float duration = ShrinkDuration;
		if (!m_HasLastVisualWorldPose || duration <= m_InstantSnapThreshold)
		{
			CancelDirectPickupBlend();
			SnapScale(HeldScale);
			m_BallController?.HoldAttachment?.ResetAttachedLocalPose();
			ApplyScaleMultiplier();
			return;
		}

		m_IsTransitioning = false;
		m_IsDirectPickupBlending = true;
		m_DirectPickupStartWorldPos = m_LastVisualWorldPosition;
		m_DirectPickupStartWorldRot = m_LastVisualWorldRotation;
		m_DirectPickupStartScale = m_CurrentScale;
		m_DirectPickupElapsed = 0.0f;
		m_DirectPickupDuration = duration;
	}

	private void UpdateDirectPickupBlend()
	{
		BallHoldAttachment attachment = m_BallController.HoldAttachment;
		Transform visualRoot = attachment.VisualRoot;
		if (visualRoot == null)
		{
			EndDirectPickupBlend();
			return;
		}

		Transform holdPoint = attachment.HoldPoint;
		if (holdPoint == null)
		{
			return;
		}

		m_DirectPickupElapsed += Time.deltaTime;
		float rawT = m_DirectPickupDuration > 0.0001f
			? Mathf.Clamp01(m_DirectPickupElapsed / m_DirectPickupDuration)
			: 1.0f;

		float invT = 1.0f - rawT;
		float scaleT = 1.0f - invT * invT * invT;
		float poseT = Mathf.SmoothStep(0.0f, 1.0f, rawT);

		visualRoot.position = Vector3.Lerp(m_DirectPickupStartWorldPos, holdPoint.position, poseT);
		visualRoot.rotation = Quaternion.Slerp(m_DirectPickupStartWorldRot, holdPoint.rotation, poseT);
		m_CurrentScale = Mathf.Lerp(m_DirectPickupStartScale, HeldScale, scaleT);

		if (rawT >= 1.0f)
		{
			EndDirectPickupBlend();
		}
	}

	private void EndDirectPickupBlend()
	{
		m_IsDirectPickupBlending = false;
		SnapScale(HeldScale);
		m_BallController?.HoldAttachment?.ResetAttachedLocalPose();
	}

	private void CancelDirectPickupBlend()
	{
		m_IsDirectPickupBlending = false;
		m_DirectPickupElapsed = 0.0f;
	}

	private void CacheVisualWorldPose()
	{
		Transform visualRoot = m_BallController != null && m_BallController.HoldAttachment != null
			? m_BallController.HoldAttachment.VisualRoot
			: null;
		if (visualRoot == null)
		{
			m_HasLastVisualWorldPose = false;
			return;
		}

		m_LastVisualWorldPosition = visualRoot.position;
		m_LastVisualWorldRotation = visualRoot.rotation;
		m_HasLastVisualWorldPose = true;
	}

	private void UpdatePullScale(byte pullPhase)
	{
		float duration = m_BallController.PullVisualDuration;
		double now = m_BallController.NetworkManager != null
			? m_BallController.NetworkManager.ServerTime.Time
			: Time.timeAsDouble;

		float t = duration > 0.001f
			? Mathf.Clamp01((float)(now - m_BallController.PullVisualStartedAt) / duration)
			: 1.0f;

		float easedT = Mathf.SmoothStep(0.0f, 1.0f, t);
		if (pullPhase == 1)
		{
			float midTarget = Mathf.Lerp(m_PullPhaseStartScale, HeldScale, m_PullPhaseOneShrinkRatio);
			m_CurrentScale = Mathf.Lerp(m_PullPhaseStartScale, midTarget, easedT);
			return;
		}

		// Phase 2(Contain)はキャッチ確定タイミングに合わせてHeldScaleへ収束させる
		m_CurrentScale = Mathf.Lerp(m_PullPhaseStartScale, HeldScale, easedT);
	}

	private void UpdateTransitionScale()
	{
		if (!m_IsTransitioning)
		{
			return;
		}

		if (m_TransitionDuration <= 0.001f)
		{
			SnapScale(m_TargetScale);
			return;
		}

		m_TransitionElapsed += Time.deltaTime;
		float t = Mathf.Clamp01(m_TransitionElapsed / m_TransitionDuration);
		m_CurrentScale = Mathf.Lerp(m_TransitionStartScale, m_TargetScale, Mathf.SmoothStep(0.0f, 1.0f, t));
		if (t >= 1.0f)
		{
			m_CurrentScale = m_TargetScale;
			m_IsTransitioning = false;
		}
	}

	private void StartTransition(float targetScale, float duration)
	{
		if (Mathf.Approximately(m_CurrentScale, targetScale))
		{
			SnapScale(targetScale);
			return;
		}

		m_TransitionStartScale = m_CurrentScale;
		m_TargetScale = targetScale;
		m_TransitionElapsed = 0.0f;
		m_TransitionDuration = Mathf.Max(m_DefaultMinDuration, duration);
		m_IsTransitioning = true;
	}

	private void SnapScale(float scale)
	{
		m_CurrentScale = scale;
		m_TransitionStartScale = scale;
		m_TargetScale = scale;
		m_TransitionElapsed = 0.0f;
		m_TransitionDuration = 0.0f;
		m_IsTransitioning = false;
	}

	private void ApplyScaleMultiplier()
	{
		if (m_BallController == null)
		{
			return;
		}

		m_BallController.HoldAttachment?.SetScaleMultiplier(m_CurrentScale);
		m_BallController.SetColliderScaleMultiplier(m_CurrentScale);
	}
}
