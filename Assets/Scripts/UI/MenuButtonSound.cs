using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>読み込んだ画面のメニューボタンに決定音を接続します。マウスとゲームパッドで同じクリック通知を使います。</summary>
internal static class MenuButtonSound
{
	private static Scene m_LeavingScene;
	private static Scene m_LastClickScene;
	private static int m_LastClickFrame;
	private static bool m_ExitClickPlayed;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		m_LeavingScene = default;
		m_LastClickScene = default;
		m_LastClickFrame = -1;
		m_ExitClickPlayed = false;
		SceneManager.sceneLoaded -= Bind;
		SceneManager.sceneLoaded += Bind;
	}

	internal static void Play(EGameSound cue, Transform origin)
	{
		if (cue == EGameSound.MenuClick && !AcceptClick(origin.gameObject.scene)) return;
		var network = Unity.Netcode.NetworkManager.Singleton;
		var player = network != null && network.IsClient ? network.LocalClient?.PlayerObject : null;
		var audience = GameSoundBank.Audience(cue);
		if ((audience & ~ESoundAudience.Self) != 0 && player != null && player.TryGetComponent(out PlayerController controller))
			controller.EmitMovementSound(cue);
		else if ((audience & ESoundAudience.Self) != 0)
			GameSoundBank.Play(cue, origin);
	}

	/// <summary>読み込みが受理されたフレームの決定音だけを通し、旧画面で再通知されても重ねません。</summary>
	internal static void NotifySceneExit()
	{
		Scene scene = SceneManager.GetActiveScene();
		if (m_LeavingScene == scene) return;
		m_LeavingScene = scene;
		m_ExitClickPlayed = m_LastClickScene == scene && m_LastClickFrame == Time.frameCount;
	}

	private static bool AcceptClick(Scene scene)
	{
		if (m_LastClickScene == scene && m_LastClickFrame == Time.frameCount) return false;
		if (scene == m_LeavingScene)
		{
			if (m_ExitClickPlayed) return false;
			m_ExitClickPlayed = true;
		}
		m_LastClickScene = scene;
		m_LastClickFrame = Time.frameCount;
		return true;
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
