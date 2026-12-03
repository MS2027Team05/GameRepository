using Unity.Netcode;

public partial class BallController
{
	/// <summary>サーバーが確定したボール接触を各参加端末に一度だけ届けます。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
	internal void PlayBallSoundRpc(EGameSound cue, UnityEngine.Vector3 point, ulong actorId, ETeamType team, ESoundAudience audience)
	{
		if (!ReplayPlayer.IsReplayActive && (cue == EGameSound.BallImpact || GameSoundAudience.CanHear(audience, actorId, team)))
			GameSoundBank.Play(cue, VisualTransform, point);
	}
}
