using Unity.Netcode;

public partial class BallController
{
	/// <summary>サーバーが確定したボール接触を各参加端末に一度だけ届けます。</summary>
	[Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
	internal void PlayBallSoundRpc(EGameSound cue)
	{
		if (!ReplayPlayer.IsReplayActive) GameSoundBank.Play(cue, VisualTransform);
	}
}
