using UnityEngine;

/// <summary>
/// チュートリアルNPCの役割・表示名・外見設定を保持するScriptableObject。
/// </summary>
[CreateAssetMenu(fileName = "TutorialNpcProfilePreset", menuName = "Game/Tutorial/NPC Profile Preset")]
public sealed class TutorialNpcProfilePreset : ScriptableObject
{
	[Header("役割・表示設定")]
	[SerializeField] private ETutorialNpcRole m_Role;
	[SerializeField] private string m_DisplayName;
	[SerializeField] private ECharacterType m_CharacterType;
	[SerializeField] private EHighlightColor m_HighlightColor;

	/// <summary>
	/// NPCの役割を取得します。
	/// </summary>
	public ETutorialNpcRole Role => m_Role;

	/// <summary>
	/// NPCの表示名を取得します。
	/// </summary>
	public string DisplayName => m_DisplayName;

	/// <summary>
	/// NPCのキャラクターモデル種別を取得します。
	/// </summary>
	public ECharacterType CharacterType => m_CharacterType;

	/// <summary>
	/// NPCのハイライトカラーを取得します。
	/// </summary>
	public EHighlightColor HighlightColor => m_HighlightColor;
}
