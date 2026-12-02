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

	private static void Bind(Scene scene, LoadSceneMode mode)
	{
		foreach (GameObject root in scene.GetRootGameObjects())
		{
			foreach (Button button in root.GetComponentsInChildren<Button>(true))
			{
				button.onClick.AddListener(() => GameSoundBank.Play(EGameSound.MenuClick, button.transform));
			}
		}
	}
}
