using UnityEngine;

/// <summary>
/// 端末に保存されたフレームレート上限設定を起動時および設定変更時に反映するクラス。
/// </summary>
public static class FrameRateLimitApplier
{
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Initialize()
	{
		LocalPlayerProfilePreferences.OnFrameRateLimitChanged -= Apply;
		LocalPlayerProfilePreferences.OnFrameRateLimitChanged += Apply;
		Apply(LocalPlayerProfilePreferences.GetFrameRateLimit());
	}

	/// <summary>
	/// 指定されたフレームレート上限を QualitySettings と Application に適用します。
	/// </summary>
	public static void Apply(EFrameRateLimit frameRateLimit)
	{
		// VSync が有効だと Application.targetFrameRate が無視されるため 0 に固定する
		QualitySettings.vSyncCount = 0;
		Application.targetFrameRate = ResolveTargetFrameRate(frameRateLimit);
	}

	/// <summary>
	/// 設定種別に対応する Application.targetFrameRate 値を返します。
	/// </summary>
	public static int ResolveTargetFrameRate(EFrameRateLimit frameRateLimit)
	{
		switch (frameRateLimit)
		{
			case EFrameRateLimit.Fps60:
				return 60;
			case EFrameRateLimit.Fps144:
				return 144;
			case EFrameRateLimit.Unlimited:
				return -1;
			default:
				return 60;
		}
	}
}
