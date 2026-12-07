using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>方向入力で新しく選ばれた項目だけが移動音を鳴らします。初期フォーカスやクリックは対象外です。</summary>
[DisallowMultipleComponent]
public sealed class MenuNavigationSound : MonoBehaviour, ISelectHandler
{
	public void OnSelect(BaseEventData eventData)
	{
		if (eventData is AxisEventData) MenuButtonSound.Play(EGameSound.MenuMove, transform);
	}
}
