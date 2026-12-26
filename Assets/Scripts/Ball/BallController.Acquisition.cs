using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 引き寄せの距離判定・Contain区間・描画の時刻補正を担当します。
/// 所持の確定は従来と同じくサーバーだけが行います。
/// </summary>
public partial class BallController
{
	private struct PullVisualState : INetworkSerializable, IEquatable<PullVisualState>
	{
		public byte m_Phase;
		public ulong m_TargetId;
		public Vector3 m_StartPosition;
		public double m_StartedAt;
		public float m_Duration;
		public float m_StopDistance;
		public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
		{
			serializer.SerializeValue(ref m_Phase); serializer.SerializeValue(ref m_TargetId);
			serializer.SerializeValue(ref m_StartPosition); serializer.SerializeValue(ref m_StartedAt);
			serializer.SerializeValue(ref m_Duration); serializer.SerializeValue(ref m_StopDistance);
		}
		public bool Equals(PullVisualState other) => m_Phase == other.m_Phase && m_TargetId == other.m_TargetId &&
			m_StartPosition == other.m_StartPosition && m_StartedAt.Equals(other.m_StartedAt) &&
			m_Duration.Equals(other.m_Duration) && m_StopDistance.Equals(other.m_StopDistance);
	}

	private readonly NetworkVariable<PullVisualState> m_PullVisualState = new NetworkVariable<PullVisualState>();
	private PlayerBallCarrier m_PullVisualTarget;
	private PlayerBallCarrier m_ServerPullTarget;

	public byte PullVisualPhase => m_PullVisualState.Value.m_Phase;
	public double PullVisualStartedAt => m_PullVisualState.Value.m_StartedAt;
	public float PullVisualDuration => m_PullVisualState.Value.m_Duration;

	private void HandlePullVisualChanged(PullVisualState previous, PullVisualState current)
	{
		if (previous.m_TargetId != current.m_TargetId) m_PullVisualTarget = null;
		if (current.m_Phase == 0) RestorePullVisual();
	}

	private void RestorePullVisual()
	{
		if (m_VisualRoot != null && m_VisualRoot.parent == transform && m_HoldAttachment != null)
		{
			m_VisualRoot.localPosition = m_HoldAttachment.OriginalLocalPosition;
			m_VisualRoot.localRotation = m_HoldAttachment.OriginalLocalRotation;
		}
	}

	private static Vector3 EvaluatePullPosition(PullVisualState state, double time, Vector3 target)
	{
		float t = state.m_Duration > 0f ? Mathf.Clamp01((float)(time - state.m_StartedAt) / state.m_Duration) : 1f;
		Vector3 position = Vector3.Lerp(state.m_StartPosition, target, Mathf.SmoothStep(0f, 1f, t));
		if (state.m_Phase == 1 && (position - target).sqrMagnitude < state.m_StopDistance * state.m_StopDistance)
		{
			// Containの通知が遅れても、先にボールだけが手元へ到着しないよう境界で待機します。
			Vector3 fromTarget = state.m_StartPosition - target;
			position = fromTarget.sqrMagnitude > state.m_StopDistance * state.m_StopDistance
				? target + fromTarget.normalized * state.m_StopDistance : state.m_StartPosition;
		}
		return position;
	}

	private bool UpdatePullVisual()
	{
		PullVisualState state = m_PullVisualState.Value;
		if (state.m_Phase == 0 || m_VisualRoot == null ||
			HasHolder && m_CurrentHolderNetworkObjectId.Value == state.m_TargetId) return false;
		if (m_PullVisualTarget == null && NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(state.m_TargetId, out NetworkObject target))
			m_PullVisualTarget = target.GetComponent<PlayerBallCarrier>();
		if (m_PullVisualTarget == null || m_PullVisualTarget.BallHoldPoint == null) return false;
		m_HoldAttachment.Restore();
		m_VisualRoot.position = EvaluatePullPosition(state, NetworkManager.ServerTime.Time, m_PullVisualTarget.BallHoldPoint.position);
		return true;
	}

	private IEnumerator ElectricStealPullCoroutine(NetworkObject newHolderNetworkObject, PlayerBallCarrier newHolder,
		ulong newHolderClientId, ulong newHolderNetworkObjectId, bool stolenFromEnemy, ETeamType newHolderTeam)
	{
		BallAcquisitionAnimationSettings settings = newHolder.AcquisitionSettings;
		double startedAt = NetworkManager.ServerTime.Time;
		m_ServerPullTarget = newHolder;
		newHolder.BeginPullServer(this, startedAt);
		float containDuration = settings.GetDuration(EBallAcquisitionPhase.Contain, newHolder.IsAirPullServer);
		PullVisualState motion = new PullVisualState
		{
			m_Phase = 1,
			m_TargetId = newHolderNetworkObjectId,
			m_StartPosition = transform.position,
			m_StartedAt = startedAt,
			m_Duration = Mathf.Max(0.01f, m_ElectricStealPullDuration),
			m_StopDistance = settings.ContainStartDistance
		};
		m_PullVisualState.Value = motion;
		bool contained = false;
		while (CanContinuePull(newHolderNetworkObject, newHolder))
		{
			double now = NetworkManager.ServerTime.Time;
			newHolder.SamplePullPose(contained ? EBallAcquisitionPhase.Contain : EBallAcquisitionPhase.Running, motion.m_StartedAt);
			Vector3 target = newHolder.BallHoldPoint.position;
			Vector3 position = EvaluatePullPosition(motion, now, target);
			if (!contained && (position - target).sqrMagnitude <= motion.m_StopDistance * motion.m_StopDistance + 0.0001f)
			{
				contained = true;
				motion.m_Phase = 2; motion.m_StartPosition = position; motion.m_StartedAt = now;
				motion.m_Duration = containDuration; motion.m_StopDistance = 0f;
				m_PullVisualState.Value = motion;
				newHolder.NotifyPullContainServer(now);
				newHolder.SamplePullPose(EBallAcquisitionPhase.Contain, now);
			}
			transform.position = position;
			if (contained && now - motion.m_StartedAt >= motion.m_Duration)
			{
				double catchAt = motion.m_StartedAt + motion.m_Duration;
				// Catchの先頭姿勢を評価してから、そのジョイントへ到着させて所持を確定します。
				newHolder.SamplePullPose(EBallAcquisitionPhase.Catch, catchAt);
				if (AttachToHolder(newHolderNetworkObject, newHolder))
				{
					m_CurrentHolderId.Value = newHolderClientId;
					m_CurrentHolderNetworkObjectId.Value = newHolderNetworkObjectId;
					m_HasHolder.Value = true;
					var soundProfile = newHolderNetworkObject.GetComponent<PlayerNetworkProfile>();
					PlayBallSoundRpc(
						EGameSound.BallCatch,
						newHolder.BallHoldPoint.position,
						newHolderClientId,
						soundProfile != null ? soundProfile.Team : newHolderTeam,
						GameSoundBank.Audience(EGameSound.BallCatch));
					m_IsShotInFlight.Value = false;
					m_WasFriendlyPassAssisted = false; m_LastAssistClientId = 0;
					m_CurrentPassChainCount = 0; m_IsGoalHomingInFlight = false;
					newHolder.NotifyPullCatchServer(catchAt);
					m_PullVisualState.Value = default;
					m_ServerPullTarget = null;
					m_IsStealing = false; m_ElectricStealCoroutine = null;
					if (stolenFromEnemy) BallStolenFromEnemy?.Invoke(newHolderClientId, newHolderTeam, newHolderNetworkObject.transform.position);
					// 接触取得ではなく、電撃による引き寄せ後の所持確定だけを達成通知します。
					NotifyTutorialBallAction(newHolderClientId, ETutorialCondition.BallSteal);
					yield break;
				}
				break;
			}
			yield return null;
		}
		if (newHolder != null) newHolder.NotifyPullCancelledServer(this);
		m_ServerPullTarget = null;
		m_PullVisualState.Value = default;
		m_CurrentHolderId.Value = 0; m_CurrentHolderNetworkObjectId.Value = 0;
		m_Rigidbody.isKinematic = IsMatchPaused;
		if (m_PhysicsCollider != null) m_PhysicsCollider.enabled = true;
		m_IsStealing = false; m_ElectricStealCoroutine = null;
	}

	private bool CanContinuePull(NetworkObject targetObject, PlayerBallCarrier target)
	{
		return CanPlayMatch() && targetObject != null && targetObject.IsSpawned && target != null &&
			target.BallHoldPoint != null && !target.HasBall && target.IsPullReservationValid(this);
	}

	private void CancelPullPresentation()
	{
		if (m_ServerPullTarget != null) m_ServerPullTarget.NotifyPullCancelledServer(this);
		m_ServerPullTarget = null;
		if (IsServer && IsSpawned) m_PullVisualState.Value = default;
		m_PullVisualTarget = null;
		RestorePullVisual();
	}
}
