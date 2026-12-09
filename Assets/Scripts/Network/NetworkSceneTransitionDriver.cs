using UnityEngine;

/// <summary>音声の再生状態に依存せず、ネットワークシーン遷移の有限時間待機を進めます。</summary>
internal sealed class NetworkSceneTransitionDriver : MonoBehaviour
{
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		var root = new GameObject(nameof(NetworkSceneTransitionDriver));
		DontDestroyOnLoad(root);
		root.AddComponent<NetworkSceneTransitionDriver>();
	}

	private void Update() => NetworkSceneTimeoutController.UpdateAudioTransition();
}
