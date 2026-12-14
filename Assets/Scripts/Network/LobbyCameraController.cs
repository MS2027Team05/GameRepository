using DG.Tweening;
using UnityEngine;

/// <summary>
/// ロビー画面におけるカメラ視点(全体ビュー ⇔ ローカルプレイヤーのキャラクリ用アップビュー)の
/// スムーズな補間遷移を担当するクラス。
/// </summary>
public sealed class LobbyCameraController : MonoBehaviour
{
	private const float m_DefaultTransitionDuration = 0.45f;
	private const Ease m_DefaultTransitionEase = Ease.OutCubic;
	private const float m_FallbackCustomizeFov = 35f;

	[Header("参照")]
	[SerializeField] private Camera m_TargetCamera;
	[SerializeField] private LobbyCharacterDisplayManager m_CharacterDisplayManager;

	[Header("全体ビュー設定(未設定時はシーン配置のMainCamera初期値を維持)")]
	[Tooltip("全体ビュー用のアンカーTransform(設定時は最優先で使用)")]
	[SerializeField] private Transform m_OverviewAnchor;
	[Tooltip("有効時、下のPosition/EulerAngles/FOVを全体ビューとして起動時に適用します")]
	[SerializeField] private bool m_UseExplicitOverviewTransform;
	[SerializeField] private Vector3 m_OverviewPosition;
	[SerializeField] private Vector3 m_OverviewEulerAngles;
	[SerializeField] private float m_OverviewFov;

	[Header("キャラクリ用アップビュー既定設定(スロット個別のAnchor未設定時に使用)")]
	[Tooltip("台座目標ワールド座標からのカメラ移動先オフセット")]
	[SerializeField] private Vector3 m_DefaultCustomizeCameraOffset;
	[Tooltip("台座目標ワールド座標からのカメラ注視点オフセット")]
	[SerializeField] private Vector3 m_DefaultCustomizeLookAtOffset;
	[Tooltip("キャラクリ時のカメラFOV(0以下時は現在のカメラFOVを維持)")]
	[SerializeField] private float m_DefaultCustomizeFov;

	[Header("遷移アニメーション設定")]
	[Tooltip("視点遷移の所要時間(秒、0以下時は既定値0.45秒)")]
	[SerializeField] private float m_TransitionDuration;
	[Tooltip("視点遷移イージング(Unset時はOutCubic)")]
	[SerializeField] private Ease m_TransitionEase;

	private Vector3 m_ResolvedOverviewPos;
	private Quaternion m_ResolvedOverviewRot;
	private float m_ResolvedOverviewFov;
	private bool m_HasInitializedOverview;
	private Sequence m_ActiveSequence;

	private void Awake()
	{
		ResolveReferences();
		CaptureOrApplyOverviewState();
	}

	private void OnDestroy()
	{
		KillActiveTransition();
	}

	/// <summary>
	/// 通常ロビーの全体ビューへカメラを移動します。
	/// </summary>
	public void TransitionToOverview(bool immediate = false)
	{
		ResolveReferences();
		CaptureOrApplyOverviewState();

		if (m_TargetCamera == null)
		{
			return;
		}

		GetOverviewPose(out Vector3 targetPos, out Quaternion targetRot, out float targetFov);
		MoveCamera(targetPos, targetRot, targetFov, immediate);
	}

	/// <summary>
	/// 指定したクライアントの台座および背後ロッカーを映すキャラクリ用アップビューへカメラを移動します。
	/// </summary>
	public bool TransitionToCustomizeView(ulong clientId, bool immediate = false)
	{
		ResolveReferences();
		CaptureOrApplyOverviewState();

		if (m_TargetCamera == null || m_CharacterDisplayManager == null)
		{
			return false;
		}

		if (!m_CharacterDisplayManager.TryGetPlayerCustomizeTarget(
			clientId,
			out Vector3 slotWorldPos,
			out Transform customAnchor))
		{
			return false;
		}

		Vector3 targetPos;
		Quaternion targetRot;
		float targetFov = m_DefaultCustomizeFov > 0.01f
			? m_DefaultCustomizeFov
			: (m_ResolvedOverviewFov > 0.01f ? m_ResolvedOverviewFov : m_FallbackCustomizeFov);

		if (customAnchor != null)
		{
			targetPos = customAnchor.position;
			targetRot = customAnchor.rotation;
		}
		else
		{
			float displayScale = m_CharacterDisplayManager.CharacterDisplayScale;
			Vector3 camOffset = m_DefaultCustomizeCameraOffset * displayScale;
			Vector3 lookOffset = m_DefaultCustomizeLookAtOffset * displayScale;

			targetPos = slotWorldPos + camOffset;
			Vector3 lookTarget = slotWorldPos + lookOffset;
			Vector3 direction = lookTarget - targetPos;
			targetRot = direction.sqrMagnitude > 0.0001f
				? Quaternion.LookRotation(direction.normalized, Vector3.up)
				: m_TargetCamera.transform.rotation;
		}

		MoveCamera(targetPos, targetRot, targetFov, immediate);
		return true;
	}

	private void ResolveReferences()
	{
		if (m_TargetCamera == null)
		{
			m_TargetCamera = Camera.main;
		}

		if (m_CharacterDisplayManager == null)
		{
			m_CharacterDisplayManager = FindFirstObjectByType<LobbyCharacterDisplayManager>();
		}
	}

	private void CaptureOrApplyOverviewState()
	{
		if (m_HasInitializedOverview || m_TargetCamera == null)
		{
			return;
		}

		m_HasInitializedOverview = true;

		if (m_OverviewAnchor != null)
		{
			m_ResolvedOverviewPos = m_OverviewAnchor.position;
			m_ResolvedOverviewRot = m_OverviewAnchor.rotation;
			m_ResolvedOverviewFov = m_OverviewFov > 0.01f ? m_OverviewFov : m_TargetCamera.fieldOfView;
			ApplyPoseImmediate(m_ResolvedOverviewPos, m_ResolvedOverviewRot, m_ResolvedOverviewFov);
			return;
		}

		if (m_UseExplicitOverviewTransform)
		{
			m_ResolvedOverviewPos = m_OverviewPosition;
			m_ResolvedOverviewRot = Quaternion.Euler(m_OverviewEulerAngles);
			m_ResolvedOverviewFov = m_OverviewFov > 0.01f ? m_OverviewFov : m_TargetCamera.fieldOfView;
			ApplyPoseImmediate(m_ResolvedOverviewPos, m_ResolvedOverviewRot, m_ResolvedOverviewFov);
			return;
		}

		m_ResolvedOverviewPos = m_TargetCamera.transform.position;
		m_ResolvedOverviewRot = m_TargetCamera.transform.rotation;
		m_ResolvedOverviewFov = m_TargetCamera.fieldOfView;
	}

	private void GetOverviewPose(out Vector3 pos, out Quaternion rot, out float fov)
	{
		if (m_OverviewAnchor != null)
		{
			pos = m_OverviewAnchor.position;
			rot = m_OverviewAnchor.rotation;
			fov = m_OverviewFov > 0.01f ? m_OverviewFov : m_ResolvedOverviewFov;
			return;
		}

		pos = m_ResolvedOverviewPos;
		rot = m_ResolvedOverviewRot;
		fov = m_ResolvedOverviewFov;
	}

	private void MoveCamera(Vector3 targetPos, Quaternion targetRot, float targetFov, bool immediate)
	{
		KillActiveTransition();

		if (immediate)
		{
			ApplyPoseImmediate(targetPos, targetRot, targetFov);
			return;
		}

		float duration = m_TransitionDuration > 0.001f ? m_TransitionDuration : m_DefaultTransitionDuration;
		Ease ease = m_TransitionEase != Ease.Unset ? m_TransitionEase : m_DefaultTransitionEase;

		m_ActiveSequence = DOTween.Sequence();
		m_ActiveSequence.SetUpdate(true);
		m_ActiveSequence.Join(m_TargetCamera.transform.DOMove(targetPos, duration).SetEase(ease));
		m_ActiveSequence.Join(m_TargetCamera.transform.DORotateQuaternion(targetRot, duration).SetEase(ease));
		m_ActiveSequence.Join(m_TargetCamera.DOFieldOfView(targetFov, duration).SetEase(ease));
	}

	private void ApplyPoseImmediate(Vector3 targetPos, Quaternion targetRot, float targetFov)
	{
		if (m_TargetCamera == null)
		{
			return;
		}

		m_TargetCamera.transform.SetPositionAndRotation(targetPos, targetRot);
		m_TargetCamera.fieldOfView = targetFov;
	}

	private void KillActiveTransition()
	{
		if (m_ActiveSequence != null)
		{
			m_ActiveSequence.Kill();
			m_ActiveSequence = null;
		}
	}
}
