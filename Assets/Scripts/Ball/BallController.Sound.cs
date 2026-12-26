using Unity.Netcode;
using UnityEngine;

public partial class BallController
{
	private bool m_FlightAudioPending;
	private ulong m_FlightAudioActor;
	private ETeamType m_FlightAudioTeam;
	private Vector3 m_FlightAudioLastPoint;
	private float m_FlightAudioTravelled;

	private void BeginFlightAudio(ulong actorId, ETeamType team)
	{
		m_FlightAudioActor = actorId;
		m_FlightAudioTeam = team;
		m_FlightAudioLastPoint = m_Rigidbody != null ? m_Rigidbody.position : transform.position;
		m_FlightAudioTravelled = 0f;
		m_FlightAudioPending = GameSoundBank.FlightSoundDistance > 0f;
	}

	private void UpdateFlightAudio()
	{
		if (!m_FlightAudioPending) return;
		AdvanceFlightAudio(m_Rigidbody != null ? m_Rigidbody.position : transform.position);
	}

	/// <summary>投球後の実際の移動区間を加算し、指定距離に達した時だけ飛翔音を通知します。</summary>
	private void AdvanceFlightAudio(Vector3 point)
	{
		if (!m_FlightAudioPending) return;
		if (HasHolder || m_IsStealing || IsMatchPaused || !m_IsShotInFlight.Value)
		{
			m_FlightAudioPending = false;
			return;
		}
		float distance = GameSoundBank.FlightSoundDistance;
		if (distance <= 0f)
		{
			m_FlightAudioPending = false;
			return;
		}
		Vector3 previous = m_FlightAudioLastPoint;
		float segment = Vector3.Distance(previous, point);
		m_FlightAudioLastPoint = point;
		float remaining = Mathf.Max(0f, distance - m_FlightAudioTravelled);
		if (segment < remaining)
		{
			m_FlightAudioTravelled += segment;
			return;
		}

		// 物理更新の途中で距離を超えた場合も、到達位置を区間内で補間します。
		Vector3 eventPoint = segment > 0f ? Vector3.Lerp(previous, point, Mathf.Clamp01(remaining / segment)) : point;
		m_FlightAudioPending = false;
		PlayBallSoundRpc(EGameSound.BallFlight, eventPoint, m_FlightAudioActor, m_FlightAudioTeam, GameSoundBank.Audience(EGameSound.BallFlight));
	}

	/// <summary>最初の衝突までの距離を確定し、以降のバウンドでは飛翔音を鳴らしません。</summary>
	internal void EndFlightAudioAtImpact(Vector3 ballPosition)
	{
		if (!m_FlightAudioPending || !IsSpawned || !IsServer) return;
		AdvanceFlightAudio(ballPosition);
		m_FlightAudioPending = false;
	}

	/// <summary>物理側から確定した衝突位置と法線方向の入射速度を受け取ります。</summary>
	internal void NotifyBallImpact(Vector3 point, float impactSpeed)
	{
		if (!IsSpawned || !IsServer || HasHolder || IsMatchPaused || m_IsStealing) return;
		if (impactSpeed > 0f) EndFlightAudioAtImpact(m_Rigidbody != null ? m_Rigidbody.position : transform.position);
		float gain = GameSoundBank.ImpactGain(impactSpeed);
		if (gain <= 0f) return;
		PlayBallImpactRpc(point, gain);
	}

	private bool ShouldMuteTutorialBallSound()
	{
		if (IsTutorialBall) return !CanInteractWithClient(NetworkManager.LocalClientId);
		MatchManager match = MatchManager.Instance;
		// 観戦端末を除き、個別練習中は本番ボールの衝突音・飛翔音なども受け取りません。
		return match != null && match.IsTutorialIsolationActive &&
			NetworkManager.LocalClient?.PlayerObject != null && !CanInteractWithClient(NetworkManager.LocalClientId);
	}

	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Unreliable)]
	private void PlayBallImpactRpc(Vector3 point, float gain)
	{
		if (ShouldMuteTutorialBallSound()) return;
		if (!ReplayPlayer.IsReplayActive) GameSoundBank.Play(EGameSound.BallImpact, VisualTransform, point, gain);
	}

	/// <summary>サーバーが確定したボールの合図を各参加端末に一度だけ届けます。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Unreliable)]
	internal void PlayBallSoundRpc(EGameSound cue, Vector3 point, ulong actorId, ETeamType team, ESoundAudience audience)
	{
		if (ShouldMuteTutorialBallSound()) return;
		if (!ReplayPlayer.IsReplayActive && (cue == EGameSound.BallImpact || GameSoundAudience.CanHear(audience, actorId, team)))
			GameSoundBank.Play(cue, VisualTransform, point);
	}
}
