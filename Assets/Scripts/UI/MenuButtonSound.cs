using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>読み込んだ画面のメニューボタンに決定音を接続します。マウスとゲームパッドで同じクリック通知を使います。</summary>
internal static class MenuButtonSound
{
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		SceneManager.sceneLoaded -= Bind;
		SceneManager.sceneLoaded += Bind;
	}

	internal static void Play(EGameSound cue, Transform origin)
	{
		var network = Unity.Netcode.NetworkManager.Singleton;
		var player = network != null && network.IsClient ? network.LocalClient?.PlayerObject : null;
		var audience = GameSoundBank.Audience(cue);
		if ((audience & ~ESoundAudience.Self) != 0 && player != null && player.TryGetComponent(out PlayerController controller))
			controller.EmitMovementSound(cue);
		else if ((audience & ESoundAudience.Self) != 0)
			GameSoundBank.Play(cue, origin);
	}

	private static void Bind(Scene scene, LoadSceneMode mode)
	{
		foreach (GameObject root in scene.GetRootGameObjects())
		{
			BindControls(root);
		}
	}

	internal static void BindControls(GameObject root)
	{
		foreach (Selectable selectable in root.GetComponentsInChildren<Selectable>(true))
		{
			if (!selectable.TryGetComponent<MenuNavigationSound>(out _))
			{
				selectable.gameObject.AddComponent<MenuNavigationSound>();
				if (selectable is Button button) button.onClick.AddListener(() => Play(EGameSound.MenuClick, button.transform));
			}
		}
	}
}
