using Unity.Netcode;
using UnityEngine;

/// <summary>
/// プレイヤーがワールド座標の有効範囲外へ移動したことを検知し、
/// 初期スポーン地点への復帰を要求します。
/// </summary>
public class PlayerOutOfBoundsRespawner : NetworkBehaviour
{
	[Header("場外復帰")]
	[Tooltip("有効にすると、設定範囲外へ出たプレイヤーを初期スポーン地点へ復帰させます。")]
	[SerializeField] private bool m_IsRespawnEnabled;

	[Header("場外判定範囲(ワールド座標)")]
	[Tooltip("プレイヤーが行動できるX、Y、Z座標の下限です。")]
	[SerializeField] private Vector3 m_MinBounds;

	[Tooltip("プレイヤーが行動できるX、Y、Z座標の上限です。")]
	[SerializeField] private Vector3 m_MaxBounds;

	private IPlayerRespawnHandler m_RespawnHandler;
	private Vector3 m_RespawnPosition;
	private Quaternion m_RespawnRotation;
	private bool m_AreBoundsValid;
	private bool m_IsRespawnRequested;
	private int m_TutorialStepIndex = -1;
	private PlayerController m_PlayerController;

	/// <summary>
	/// 保存された初期スポーン復帰位置を取得します。
	/// </summary>
	public Vector3 RespawnPosition => m_RespawnPosition;

	/// <summary>
	/// 保存された初期スポーン復帰回転を取得します。
	/// </summary>
	public Quaternion RespawnRotation => m_RespawnRotation;

	/// <summary>
	/// ネットワーク生成時の位置と回転を復帰地点として保存します。
	/// </summary>
	public override void OnNetworkSpawn()
	{
		if (!IsOwner)
		{
			return;
		}

		m_RespawnHandler = GetComponent<IPlayerRespawnHandler>();
		m_PlayerController = GetComponent<PlayerController>();
		SetTutorialStepIndex(-1);
		m_RespawnPosition = transform.position;
		m_RespawnRotation = transform.rotation;
		m_AreBoundsValid = AreBoundsValid();

		if (!m_IsRespawnEnabled)
		{
			return;
		}

		if (!m_AreBoundsValid)
		{
			Debug.LogError(
				"[PlayerOutOfBoundsRespawner] " +
				"場外判定範囲が不正です。各軸でMin BoundsをMax Boundsより小さく設定してください。",
				this);
		}

		if (m_RespawnHandler == null)
		{
			Debug.LogError(
				"[PlayerOutOfBoundsRespawner] " +
				"IPlayerRespawnHandlerを実装したコンポーネントが見つかりません。",
				this);
		}
	}

	/// <summary>
	/// Ownerに現在の課題を設定します。負数は本番の復帰範囲を使用する指定です。
	/// </summary>
	internal void SetTutorialStepIndex(int stepIndex)
	{
		m_TutorialStepIndex = stepIndex;
		m_IsRespawnRequested = false;
	}

	private void FixedUpdate()
	{
		if ((!m_IsRespawnEnabled && m_TutorialStepIndex < 0) || !IsSpawned || !IsOwner ||
			m_RespawnHandler == null)
		{
			return;
		}

		// 再配置中は復帰を要求しません。
		if (m_TutorialStepIndex >= 0 && m_PlayerController != null && !m_PlayerController.IsMatchActionEnabled)
		{
			m_IsRespawnRequested = false;
			return;
		}

		if (m_TutorialStepIndex >= 0)
		{
			MatchManager match = MatchManager.Instance;
			// 達成演出中・移行中は旧課題の範囲へ戻さず、次の範囲内へ移動できるようにします。
			if (match != null && match.IsTutorialIsolationActive &&
				(!match.IsTutorialPlayerActive(OwnerClientId) ||
				!match.TryGetTutorialStepIndex(OwnerClientId, out int activeStepIndex) ||
				activeStepIndex != m_TutorialStepIndex))
			{
				m_IsRespawnRequested = false;
				return;
			}
			if (match != null && match.TryGetTutorialStep(m_TutorialStepIndex, out TutorialStep step))
			{
				Transform spawn = step.PlayerSpawnPoint;
				if (spawn != null)
				{
					if (step.Contains(transform.position))
					{
						m_IsRespawnRequested = false;
					}
					else if (!m_IsRespawnRequested)
					{
						m_IsRespawnRequested = true;
						if (m_PlayerController != null)
						{
							m_PlayerController.RespawnForTutorialStep(m_TutorialStepIndex, spawn.position, spawn.rotation);
						}
						else
						{
							m_RespawnHandler.Respawn(spawn.position, spawn.rotation);
						}
					}
				}
			}
			return;
		}

		if (m_AreBoundsValid)
		{
			TryRespawn(IsOutsideBounds(transform.position), m_RespawnPosition, m_RespawnRotation);
		}
	}

	private void TryRespawn(bool isOutsideBounds, Vector3 position, Quaternion rotation)
	{
		if (!isOutsideBounds)
		{
			m_IsRespawnRequested = false;
			return;
		}

		if (m_IsRespawnRequested)
		{
			return;
		}

		m_IsRespawnRequested = true;
		m_RespawnHandler.Respawn(position, rotation);
	}

	/// <summary>
	/// 指定された座標が有効範囲外か確認します。
	/// </summary>
	/// <param name="position">確認対象のワールド座標</param>
	/// <returns>いずれかの軸が範囲外の場合はtrue</returns>
	private bool IsOutsideBounds(Vector3 position)
	{
		return
			position.x < m_MinBounds.x ||
			position.y < m_MinBounds.y ||
			position.z < m_MinBounds.z ||
			position.x > m_MaxBounds.x ||
			position.y > m_MaxBounds.y ||
			position.z > m_MaxBounds.z;
	}

	/// <summary>
	/// 全軸の下限が上限より小さいことを確認します。
	/// </summary>
	private bool AreBoundsValid()
	{
		return
			m_MinBounds.x < m_MaxBounds.x &&
			m_MinBounds.y < m_MaxBounds.y &&
			m_MinBounds.z < m_MaxBounds.z;
	}

	private void OnDrawGizmosSelected()
	{
		if (!AreBoundsValid())
		{
			return;
		}

		Vector3 center = (m_MinBounds + m_MaxBounds) * 0.5f;
		Vector3 size = m_MaxBounds - m_MinBounds;

		Color previousColor = Gizmos.color;
		Gizmos.color = Color.cyan;
		Gizmos.DrawWireCube(center, size);
		Gizmos.color = previousColor;
	}
}
