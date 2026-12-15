using UnityEngine;

/// <summary>
/// 通常投球と追尾パスの手離れ姿勢を合わせ、Hostの射出位置へ描画を引き渡します。
/// 同期待ちの位置調整はVisualRootだけに適用します。
/// </summary>
public partial class BallController
{
	private uint m_ThrowVersionAtPickup;
	private bool m_WasAttachedToHolder;
	private Pose? m_ReleaseVisualPose;

	// 所持中の得点距離は、描画を手離れ位置に保つ間も従来どおりジョイントを基準にします。
	private Vector3 HeldBallPosition => m_ReleaseVisualPose.HasValue && m_AppliedHolder != null && m_AppliedHolder.BallHoldPoint != null
		? m_AppliedHolder.BallHoldPoint.position : VisualTransform.position;

	/// <summary>
	/// Clientの追尾パスも、要求が届いた時点の手の位置ではなく通知位置から開始します。
	/// Host本人は手離れ通知で既に姿勢を評価しているため、そのまま解放します。
	/// </summary>
	private bool DetachForHomingPass()
	{
		PlayerAnimationController animation = m_AppliedHolder != null ? m_AppliedHolder.ThrowAnimation : null;
		bool sampled = animation != null && !animation.IsOwner && animation.IsThrowPlaying && animation.TrySampleThrowRelease();
		try
		{
			return DetachFromHolder(true);
		}
		finally
		{
			if (sampled) animation.RestoreThrowPose();
		}
	}

	/// <summary>
	/// NGOは親子解除の通知後にメッセージ内のワールド座標を適用します。
	/// PreLateUpdateで古い補間座標が書き戻される前に、その位置を一度だけ保存します。
	/// </summary>
	private void Update()
	{
		if (!m_WasAttachedToHolder || transform.parent != null) return;

		m_WasAttachedToHolder = false;
		m_ReleaseVisualPose = new Pose(transform.TransformPoint(VisualDefaultLocalPosition),
			transform.rotation * VisualDefaultLocalRotation);
		ApplyReleaseVisualPose();
	}

	/// <summary>
	/// 所持者IDの変更通知ではHasHolderがまだ古い場合があります。
	/// ここでは親子解除と投球番号を確認し、射出の成否は全項目の反映後にLateUpdateで判定します。
	/// </summary>
	private void BeginDetachedThrowVisual(PlayerBallCarrier holder)
	{
		if (IsServer || !IsSpawned || transform.parent != null || m_ThrowFlight.HasValue) return;

		// 同じフレームなら親子解除メッセージの座標、別フレームなら補間前に保存した座標を使います。
		Vector3 origin = !m_WasAttachedToHolder && m_ReleaseVisualPose.HasValue
			? m_ReleaseVisualPose.Value.position : transform.TransformPoint(VisualDefaultLocalPosition);
		BeginThrowFlightVisual(holder, origin);
	}

	/// <summary>
	/// 手離れ後にジョイントが下がっても、所持解除の同期待ちでボールを引き戻さないようにします。
	/// 親子解除が届いた後は、手元よりHostから受け取った位置を優先します。
	/// </summary>
	private bool UpdateReleaseVisual(PlayerBallCarrier holder)
	{
		if (!m_HoldAttachment.HasVisualRoot) return false;
		if (IsServer && holder.IsOwner) return false;

		if (transform.parent == holder.transform)
		{
			m_WasAttachedToHolder = !IsServer;
			PlayerAnimationController animation = holder.ThrowAnimation;
			if (animation == null || animation.ThrowVersion == m_ThrowVersionAtPickup || !animation.HasReachedThrowRelease)
			{
				m_ReleaseVisualPose = null;
				return false;
			}

			if (!m_ReleaseVisualPose.HasValue)
			{
				Transform hand = holder.BallHoldPoint;
				if (hand == null || !animation.TrySampleThrowRelease()) return false;
				m_ReleaseVisualPose = new Pose(hand.position, hand.rotation);
				animation.RestoreThrowPose();
			}
		}

		// 取得時に所持情報だけが先に届いた場合も、別の親へ取り付けません。
		if (m_VisualRoot.parent != transform)
		{
			m_HoldAttachment.Restore();
		}
		ApplyReleaseVisualPose();
		if (m_ReleaseVisualPose.HasValue) BeginThrowFlightVisual(holder, m_ReleaseVisualPose.Value.position);
		return true;
	}

	/// <summary>
	/// Hostの射出とClientの表示に同じ照準補正を使います。
	/// 照準が近すぎる場合や手の後ろにある場合は入力方向を維持します。
	/// </summary>
	private static Vector3 ResolveThrowDirection(Vector3 origin, Vector3 direction, Vector3 targetPoint)
	{
		Vector3 toTarget = targetPoint - origin;
		float distanceSquared = toTarget.sqrMagnitude;
		return float.IsFinite(distanceSquared) && distanceSquared > 0.000001f && Vector3.Dot(toTarget, direction) > 0f
			? toTarget.normalized : direction;
	}

	private void ApplyReleaseVisualPose()
	{
		if (!m_ReleaseVisualPose.HasValue) return;
		Pose pose = m_ReleaseVisualPose.Value;
		m_VisualRoot.SetPositionAndRotation(pose.position, pose.rotation);
	}

	private void ResetReleaseVisual()
	{
		m_WasAttachedToHolder = false;
		if (!m_ReleaseVisualPose.HasValue) return;
		m_ReleaseVisualPose = null;
		if (m_VisualRoot != null && m_VisualRoot.parent == transform)
		{
			m_VisualRoot.SetLocalPositionAndRotation(VisualDefaultLocalPosition, VisualDefaultLocalRotation);
		}
	}
}
