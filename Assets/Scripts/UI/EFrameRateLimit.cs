/// <summary>
/// フレームレート上限の設定種別を表します。
/// </summary>
public enum EFrameRateLimit
{
	/// <summary>60 FPS に制限します。</summary>
	Fps60 = 0,

	/// <summary>144 FPS に制限します。</summary>
	Fps144 = 1,

	/// <summary>上限を設けません (無制限)。</summary>
	Unlimited = 2
}
