using UnityEngine;

/// <summary>
/// 1つの課題の配置地点・行動範囲・達成条件の種類を定義します。
/// Boundsは物理判定に参加しないBoxColliderを設定のために使用します。
/// </summary>
public sealed class TutorialStep : MonoBehaviour
{
	[Header("課題内の配置")]
	[SerializeField] private Transform m_PlayerSpawnPoint;
	[SerializeField] private Transform m_BallSpawnPoint;

	[Header("課題の行動範囲")]
	[Tooltip("範囲設定用のBoxColliderを指定します。Collider自体は無効にしてください。")]
	[SerializeField] private BoxCollider m_Bounds;

	[Header("課題の達成条件")]
	[Tooltip("選択した操作の成功時に次の課題へ進みます。Noneは自動達成判定を行いません。")]
	[SerializeField] private ETutorialCondition m_Condition;

	public ETutorialCondition Condition => m_Condition;
	public Transform PlayerSpawnPoint => m_PlayerSpawnPoint;
	public Transform BallSpawnPoint => m_BallSpawnPoint;
	public bool UsesBall => m_BallSpawnPoint != null;

	/// <summary>
	/// 回転を含むBoundsのローカル座標で範囲外を判定します。
	/// 無効なColliderでもcenterとsizeから判定できます。
	/// </summary>
	public bool Contains(Vector3 worldPosition)
	{
		if (m_Bounds == null)
		{
			return false;
		}

		Vector3 localPosition = m_Bounds.transform.InverseTransformPoint(worldPosition) - m_Bounds.center;
		Vector3 halfSize = m_Bounds.size * 0.5f;
		return Mathf.Abs(localPosition.x) <= halfSize.x &&
			Mathf.Abs(localPosition.y) <= halfSize.y &&
			Mathf.Abs(localPosition.z) <= halfSize.z;
	}

	internal bool TryValidateConfiguration(out string error)
	{
		if (m_PlayerSpawnPoint == null || m_Bounds == null)
		{
			error = $"{name}: Player Spawn Point と Bounds を設定してください。";
			return false;
		}

		Vector3 size = m_Bounds.size;
		Vector3 scale = m_Bounds.transform.lossyScale;
		if (size.x <= 0f || size.y <= 0f || size.z <= 0f ||
			Mathf.Approximately(scale.x, 0f) || Mathf.Approximately(scale.y, 0f) ||
			Mathf.Approximately(scale.z, 0f))
		{
			error = $"{name}: BoundsのSizeとScaleが不正です。";
			return false;
		}

		if (m_Bounds.enabled)
		{
			error = $"{name}: BoundsのBoxColliderを無効にしてください。";
			return false;
		}

		if (!Contains(m_PlayerSpawnPoint.position))
		{
			error = $"{name}: Player Spawn PointをBounds内に配置してください。";
			return false;
		}

		if (UsesBall && !Contains(m_BallSpawnPoint.position))
		{
			error = $"{name}: Ball Spawn PointをBounds内に配置してください。";
			return false;
		}

		error = null;
		return true;
	}

	private void OnDrawGizmosSelected()
	{
		if (m_Bounds == null)
		{
			return;
		}

		Matrix4x4 previousMatrix = Gizmos.matrix;
		Color previousColor = Gizmos.color;
		Gizmos.matrix = m_Bounds.transform.localToWorldMatrix;
		Gizmos.color = Color.cyan;
		Gizmos.DrawWireCube(m_Bounds.center, m_Bounds.size);
		Gizmos.matrix = previousMatrix;
		Gizmos.color = previousColor;
	}
}
