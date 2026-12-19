using TMPro;
using UnityEngine;

/// <summary>
/// ロビーの台座上に配置される表示特化キャラクターPrefab用の制御コンポーネント。
/// PlayerAppearanceへの外見反映と、頭上3Dネームテキストの表示・カメラ追従を担当します。
/// </summary>
public sealed class LobbyPlayerDisplay : MonoBehaviour
{
	[Header("コンポーネント参照")]
	[SerializeField] private PlayerAppearance m_PlayerAppearance;
	[SerializeField] private TMP_Text m_NameText;
	[Tooltip("カメラ方向へ向ける回転基準Transform(未設定時はm_NameTextのTransformを使用)")]
	[SerializeField] private Transform m_NameBillboardRoot;

	[Header("アニメーション参照(リプレイ再生用)")]
	[SerializeField] private Animator[] m_BodyAnimators;
	[SerializeField] private Animator[] m_TentacleAnimators;
	[SerializeField] private TentacleMeshController m_TentacleMeshController;

	[Header("頭上ネーム表示設定")]
	[Tooltip("有効時、頭上ネームが常にMainCameraの正面を向くように回転補正します")]
	[SerializeField] private bool m_FaceMainCamera;
	[Tooltip("有効時、中央と端の台座でのカメラ距離差による文字サイズ差を補正します")]
	[SerializeField] private bool m_KeepConstantNameScale;
	[Tooltip("スケール補正の基準カメラ距離(0以下の場合は10mとして扱います)")]
	[SerializeField] private float m_ReferenceDistance;

	private const int m_BaseLayerIndex = 0;
	private const float m_MoveBlendDuration = 0.1f;
	private static readonly int m_IdleStateHash = Animator.StringToHash("Base Layer.Idle");
	private static readonly int m_RunStateHash = Animator.StringToHash("Base Layer.Run");

	private Camera m_CachedCamera;
	private Camera m_OverrideCamera;
	private Animator[] m_FallbackAnimators;
	private ReplayPlayerAnimationDriver m_ReplayAnimationDriver;
	private Transform m_TargetBillboardTransform;
	private Vector3 m_InitialNameScale;
	private bool m_HasCachedScale;
	private bool m_IsNameVisible = true;

	private void Awake()
	{
		ResolveReferences();
		CacheInitialNameScale();
	}

	private void LateUpdate()
	{
		if (m_NameText == null || !m_NameText.gameObject.activeInHierarchy || !m_IsNameVisible)
		{
			return;
		}

		if (!m_FaceMainCamera && !m_KeepConstantNameScale)
		{
			return;
		}

		Camera targetCamera = m_OverrideCamera != null && m_OverrideCamera.isActiveAndEnabled
			? m_OverrideCamera
			: null;

		if (targetCamera == null)
		{
			if (m_CachedCamera == null || !m_CachedCamera.isActiveAndEnabled)
			{
				m_CachedCamera = Camera.main;
			}
			targetCamera = m_CachedCamera;
		}

		if (targetCamera == null || m_TargetBillboardTransform == null)
		{
			return;
		}

		if (m_FaceMainCamera)
		{
			m_TargetBillboardTransform.rotation = targetCamera.transform.rotation;
		}

		if (m_KeepConstantNameScale && m_HasCachedScale)
		{
			float distance = Vector3.Distance(m_TargetBillboardTransform.position, targetCamera.transform.position);
			float refDist = m_ReferenceDistance > 0.001f ? m_ReferenceDistance : 10f;
			float multiplier = distance / refDist;
			m_TargetBillboardTransform.localScale = m_InitialNameScale * multiplier;
		}
	}

	/// <summary>
	/// 頭上ネームのビルボード向き・距離補正に使うカメラを上書き設定します(nullで既定のMainCameraへ戻します)。
	/// </summary>
	public void SetBillboardCameraOverride(Camera overrideCamera)
	{
		m_OverrideCamera = overrideCamera;
	}

	/// <summary>
	/// 頭上3Dネームテキストの表示/非表示を切り替えます(2D UIネーム表示時はfalseにします)。
	/// </summary>
	public void SetNameTextVisible(bool visible)
	{
		m_IsNameVisible = visible;
		ResolveReferences();

		if (m_NameText != null)
		{
			m_NameText.gameObject.SetActive(visible);
		}

		if (m_NameBillboardRoot != null && m_NameBillboardRoot != transform)
		{
			m_NameBillboardRoot.gameObject.SetActive(visible);
		}
	}

	/// <summary>
	/// 表示モデルの統一スケールを設定します。
	/// </summary>
	public void SetDisplayScale(float scale)
	{
		float validScale = scale > 0.001f ? scale : 1.0f;
		transform.localScale = Vector3.one * validScale;
	}

	/// <summary>
	/// リプレイ記録済みのアニメーションスナップショットを身体・触手へ適用します。
	/// </summary>
	public void ApplyReplayAnimation(in ReplayPlayerAnimationSnapshot snapshot, PlayerAnimationCatalog catalog)
	{
		ResolveReferences();
		m_ReplayAnimationDriver?.ApplySnapshot(in snapshot, catalog);
	}

	/// <summary>
	/// リプレイ再生時などに表示用モデルの歩行アニメーション状態を切り替えます。
	/// </summary>
	public void SetMovingAnimation(bool isMoving)
	{
		ResolveReferences();
		Animator[] targetAnimators = GetBodyTargetAnimators();
		if (targetAnimators == null)
		{
			return;
		}

		int targetHash = isMoving ? m_RunStateHash : m_IdleStateHash;
		for (int i = 0; i < targetAnimators.Length; i++)
		{
			Animator animator = targetAnimators[i];
			if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
			{
				continue;
			}

			if (!animator.HasState(m_BaseLayerIndex, targetHash))
			{
				continue;
			}

			if (!Mathf.Approximately(animator.speed, 1f))
			{
				animator.speed = 1f;
			}

			AnimatorStateInfo currentState = animator.GetCurrentAnimatorStateInfo(m_BaseLayerIndex);
			if (!animator.IsInTransition(m_BaseLayerIndex) && currentState.fullPathHash == targetHash)
			{
				continue;
			}

			if (animator.IsInTransition(m_BaseLayerIndex) &&
				animator.GetNextAnimatorStateInfo(m_BaseLayerIndex).fullPathHash == targetHash)
			{
				continue;
			}

			animator.CrossFadeInFixedTime(targetHash, m_MoveBlendDuration, m_BaseLayerIndex);
		}
	}

	/// <summary>
	/// 表示用モデルのAnimator状態を初期状態へ戻します。
	/// </summary>
	public void ResetAnimationState()
	{
		ResolveReferences();
		m_ReplayAnimationDriver?.ResetToIdle(m_IdleStateHash, m_BaseLayerIndex);
	}

	/// <summary>
	/// ロビー同期データに基づいて外見(モデル・12色マテリアル・チーム色)と頭上ネームを更新します。
	/// </summary>
	public void ApplyPlayerData(LobbyPlayerData playerData, Color nameColor)
	{
		ResolveReferences();
		CacheInitialNameScale();

		if (m_PlayerAppearance != null)
		{
			m_PlayerAppearance.ApplyAppearance(
				playerData.CharacterType,
				playerData.HighlightColor,
				playerData.Team);
		}

		if (m_NameText != null)
		{
			m_NameText.text = playerData.PlayerName.ToString();
			m_NameText.color = nameColor.a > 0.001f ? nameColor : Color.white;
		}
	}

	private Animator[] GetBodyTargetAnimators()
	{
		if (m_BodyAnimators != null && m_BodyAnimators.Length > 0)
		{
			return m_BodyAnimators;
		}

		return m_FallbackAnimators;
	}

	private void ResolveReferences()
	{
		if (m_PlayerAppearance == null)
		{
			m_PlayerAppearance = GetComponent<PlayerAppearance>();
		}

		if (m_NameText == null)
		{
			m_NameText = GetComponentInChildren<TMP_Text>(true);
		}

		if (m_TargetBillboardTransform == null)
		{
			m_TargetBillboardTransform = m_NameBillboardRoot != null
				? m_NameBillboardRoot
				: (m_NameText != null ? m_NameText.transform : null);
		}

		bool hasExplicitBody = m_BodyAnimators != null && m_BodyAnimators.Length > 0;
		if (!hasExplicitBody && (m_FallbackAnimators == null || m_FallbackAnimators.Length == 0))
		{
			m_FallbackAnimators = GetComponentsInChildren<Animator>(true);
		}

		if (m_ReplayAnimationDriver == null)
		{
			Animator[] bodyAnimators = hasExplicitBody ? m_BodyAnimators : m_FallbackAnimators;
			m_ReplayAnimationDriver = new ReplayPlayerAnimationDriver(
				bodyAnimators,
				m_TentacleAnimators,
				m_TentacleMeshController);
		}
	}

	private void CacheInitialNameScale()
	{
		if (!m_HasCachedScale && m_TargetBillboardTransform != null)
		{
			m_InitialNameScale = m_TargetBillboardTransform.localScale;
			m_HasCachedScale = true;
		}
	}
}

