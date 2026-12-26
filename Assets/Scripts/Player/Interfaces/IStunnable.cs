/// <summary>
/// 電撃奪取などでスタン状態を適用・参照できるアクターのインターフェース。
/// PlayerControllerおよびTutorialNpcControllerで共通利用します。
/// </summary>
public interface IStunnable
{
	/// <summary>
	/// 現在スタン状態かどうかを取得します。
	/// </summary>
	bool IsStunned { get; }

	/// <summary>
	/// サーバー側から発生時刻付きでスタンを適用します。
	/// </summary>
	/// <param name="duration">スタン継続時間(秒)</param>
	/// <param name="serverAppliedAt">サーバー側でのスタン発生時刻</param>
	void ApplyTimedStunServer(float duration, double serverAppliedAt);
}
