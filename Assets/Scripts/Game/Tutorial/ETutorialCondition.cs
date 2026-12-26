/// <summary>
/// Inspectorで選択する課題の達成条件の種類です。
/// シーンのシリアライズを維持するため、既存値の番号は変更しません。
/// </summary>
public enum ETutorialCondition : byte
{
	None = 0,
	SpecialMove = 1,
	BallSteal = 2,
	Pass = 3,
	Shoot = 4,
}
