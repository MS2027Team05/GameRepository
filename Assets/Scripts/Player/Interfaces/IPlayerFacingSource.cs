using UnityEngine;

/// <summary>
/// 移動方向とは独立して、行動中に優先する体の向きを提供します。
/// </summary>
public interface IPlayerFacingSource
{
	/// <summary>
	/// 行動による向きの指定がある場合、ワールド回転を返します。
	/// 接地中の面への投影は移動モジュールが担当します。
	/// </summary>
	bool TryGetFacingRotation(out Quaternion rotation);
}
