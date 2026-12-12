using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 設定画面(視点感度・音量・描画設定等)のUI表示および開閉制御を担当するコンポーネント。
/// タイトル画面やゲーム内ポーズメニューから共通して再利用可能です。
/// </summary>
public class SettingsPanelController : MonoBehaviour
{
	private const float m_FallbackMinSensitivity = 0.1f;
	private const float m_FallbackMaxSensitivity = 3.0f;
	private const float m_FallbackSensitivityStep = 0.1f;
	private const float m_FallbackDefaultSensitivity = 1.0f;

	[Header("ボタン初期選択用参照")]
	[SerializeField] private LobbyUIController m_LobbyUIController;
	[SerializeField] private Button m_InitialSelectedButton;

	[Header("閉じるボタン参照")]
	[SerializeField] private Button m_CloseButton;

	[Header("FPS制限設定UI")]
	[SerializeField] private Button m_FrameRateLimitButton;
	[SerializeField] private TextMeshProUGUI m_FrameRateLimitValueText;

	[Header("視点感度設定UI(マウス / ゲームパッド共通)")]
	[SerializeField] private Slider m_LookSensitivitySlider;
	[SerializeField] private TextMeshProUGUI m_LookSensitivityValueText;
	[SerializeField] private float m_MinLookSensitivity;
	[SerializeField] private float m_MaxLookSensitivity;
	[SerializeField] private float m_LookSensitivityStep;
	[SerializeField] private float m_DefaultLookSensitivity;

	[Serializable]
	private sealed class VolumeRow
	{
		[SerializeField, Tooltip("0から100%の音量を選ぶ横スライダーです。")] private Slider m_Slider;
		[SerializeField, Tooltip("現在の音量をパーセントで表示します。")] private TextMeshProUGUI m_ValueText;

		internal Selectable NavigationTarget => m_Slider;

		internal void Bind(UnityEngine.Events.UnityAction<float> changed)
		{
			if (m_Slider != null) m_Slider.onValueChanged.AddListener(changed);
		}

		internal void Display(float gain)
		{
			int percent = Mathf.RoundToInt(100f * gain);
			if (m_Slider != null) m_Slider.SetValueWithoutNotify(percent);
			if (m_ValueText != null) m_ValueText.SetText("{0}%", percent);
		}
	}

	[Header("端末の音量")]
	[SerializeField, Tooltip("効果音とBGMの両方に掛かる全体音量です。")] private VolumeRow m_Master;
	[SerializeField, Tooltip("足音やメニュー音などの効果音に掛かる音量です。")] private VolumeRow m_Se;
	[SerializeField, Tooltip("試合中の曲に掛かる音量です。")] private VolumeRow m_Bgm;
	private readonly System.Collections.Generic.List<Selectable> m_NavigationOrder = new System.Collections.Generic.List<Selectable>();
	private bool m_VolumeChanged;

	private void OnEnable()
	{
		m_Master?.Display(SoundSystem.SoundMixerController.Master);
		m_Se?.Display(SoundSystem.SoundMixerController.Se);
		m_Bgm?.Display(SoundSystem.SoundMixerController.Bgm);
		SyncFrameRateLimitUI();
		ConfigureNavigation();
	}

	private void OnDisable()
	{
		if (!m_VolumeChanged) return;
		PlayerPrefs.Save();
		m_VolumeChanged = false;
	}

	/// <summary>設定画面が閉じられた際に発火するイベント</summary>
	public event Action OnClosed;

	private void Awake()
	{
		MenuButtonSound.BindControls(gameObject);
		if (m_CloseButton != null)
		{
			m_CloseButton.onClick.AddListener(Close);
		}

		if (m_FrameRateLimitButton != null)
		{
			m_FrameRateLimitButton.onClick.AddListener(CycleFrameRateLimit);
		}

		m_Master?.Bind(value => SetMasterVolume(value / 100f));
		m_Se?.Bind(value => SetSeVolume(value / 100f));
		m_Bgm?.Bind(value => SetBgmVolume(value / 100f));
		ConfigureLookSensitivitySlider();
		SyncLookSensitivityUI();
		SyncFrameRateLimitUI();
		ConfigureNavigation();
	}

	/// <summary>
	/// 設定画面を表示します。
	/// </summary>
	public void Open()
	{
		gameObject.SetActive(true);
		SyncLookSensitivityUI();
		SyncFrameRateLimitUI();
		ConfigureNavigation();

		Selectable initialTarget = ResolveInitialSelectable();
		if (initialTarget != null && EventSystem.current != null)
		{
			EventSystem.current.SetSelectedGameObject(null);
			EventSystem.current.SetSelectedGameObject(initialTarget.gameObject);
		}
	}

	/// <summary>
	/// 設定画面を閉じます。
	/// </summary>
	public void Close()
	{
		ClearSelectionIfInsidePanel();
		gameObject.SetActive(false);
		OnClosed?.Invoke();
		if (m_LobbyUIController != null)
		{
			m_LobbyUIController.SetInitialSelectedButton(m_InitialSelectedButton);
		}
	}

	private void ConfigureLookSensitivitySlider()
	{
		if (m_LookSensitivitySlider == null)
		{
			return;
		}

		GetSensitivityRange(out float min, out float max, out float step, out _);
		int stepCount = Mathf.Max(1, Mathf.RoundToInt((max - min) / step));

		m_LookSensitivitySlider.wholeNumbers = true;
		m_LookSensitivitySlider.minValue = 0;
		m_LookSensitivitySlider.maxValue = stepCount;
		m_LookSensitivitySlider.onValueChanged.AddListener(HandleLookSensitivitySliderChanged);
	}

	private void SyncLookSensitivityUI()
	{
		GetSensitivityRange(out float min, out float max, out float step, out float defaultVal);
		float current = Mathf.Clamp(LocalPlayerProfilePreferences.GetLookSensitivity(defaultVal), min, max);
		int stepCount = Mathf.Max(1, Mathf.RoundToInt((max - min) / step));
		int index = Mathf.Clamp(Mathf.RoundToInt((current - min) / step), 0, stepCount);
		float snapped = ConvertIndexToSensitivity(index, min, max, step);

		if (m_LookSensitivitySlider != null)
		{
			m_LookSensitivitySlider.SetValueWithoutNotify(index);
		}

		UpdateLookSensitivityValueText(snapped);
	}

	private void HandleLookSensitivitySliderChanged(float sliderValue)
	{
		GetSensitivityRange(out float min, out float max, out float step, out _);
		int stepCount = Mathf.Max(1, Mathf.RoundToInt((max - min) / step));
		int index = Mathf.Clamp(Mathf.RoundToInt(sliderValue), 0, stepCount);
		float sensitivity = ConvertIndexToSensitivity(index, min, max, step);

		LocalPlayerProfilePreferences.SetLookSensitivity(sensitivity);
		UpdateLookSensitivityValueText(sensitivity);
	}

	private void UpdateLookSensitivityValueText(float sensitivity)
	{
		if (m_LookSensitivityValueText != null)
		{
			m_LookSensitivityValueText.SetText("{0:0.0}", sensitivity);
		}
	}

	private void GetSensitivityRange(out float min, out float max, out float step, out float defaultValue)
	{
		step = m_LookSensitivityStep > 0.001f ? m_LookSensitivityStep : m_FallbackSensitivityStep;
		min = m_MinLookSensitivity > 0.001f ? m_MinLookSensitivity : m_FallbackMinSensitivity;
		max = m_MaxLookSensitivity > min ? m_MaxLookSensitivity : Mathf.Max(min + step, m_FallbackMaxSensitivity);
		defaultValue = m_DefaultLookSensitivity > 0.001f
			? Mathf.Clamp(m_DefaultLookSensitivity, min, max)
			: Mathf.Clamp(m_FallbackDefaultSensitivity, min, max);
	}

	private static float ConvertIndexToSensitivity(int index, float min, float max, float step)
	{
		float value = Mathf.Clamp(min + (index * step), min, max);
		return Mathf.Round(value * 100.0f) / 100.0f;
	}

	// --- 将来的な設定項目のプレースホルダー/拡張ポイント ---

	/// <summary>
	/// マスター音量を変更します。
	/// </summary>
	public void SetMasterVolume(float volume)
	{
		SoundSystem.SoundMixerController.SetMaster(volume);
		m_Master?.Display(SoundSystem.SoundMixerController.Master);
		m_VolumeChanged = true;
	}

	/// <summary>
	/// BGM音量を変更します。
	/// </summary>
	public void SetBgmVolume(float volume)
	{
		SoundSystem.SoundMixerController.SetBgm(volume);
		m_Bgm?.Display(SoundSystem.SoundMixerController.Bgm);
		m_VolumeChanged = true;
	}

	/// <summary>
	/// SE音量を変更します。
	/// </summary>
	public void SetSeVolume(float volume)
	{
		SoundSystem.SoundMixerController.SetSe(volume);
		m_Se?.Display(SoundSystem.SoundMixerController.Se);
		m_VolumeChanged = true;
	}

	private void CycleFrameRateLimit()
	{
		EFrameRateLimit current = LocalPlayerProfilePreferences.GetFrameRateLimit();
		EFrameRateLimit next;
		switch (current)
		{
			case EFrameRateLimit.Fps60:
				next = EFrameRateLimit.Fps144;
				break;
			case EFrameRateLimit.Fps144:
				next = EFrameRateLimit.Unlimited;
				break;
			default:
				next = EFrameRateLimit.Fps60;
				break;
		}

		LocalPlayerProfilePreferences.SetFrameRateLimit(next);
		SyncFrameRateLimitUI();
	}

	private void SyncFrameRateLimitUI()
	{
		if (m_FrameRateLimitValueText != null)
		{
			EFrameRateLimit current = LocalPlayerProfilePreferences.GetFrameRateLimit();
			m_FrameRateLimitValueText.text = FormatFrameRateLimitLabel(current);
		}
	}

	private static string FormatFrameRateLimitLabel(EFrameRateLimit frameRateLimit)
	{
		switch (frameRateLimit)
		{
			case EFrameRateLimit.Fps60:
				return "60 FPS";
			case EFrameRateLimit.Fps144:
				return "144 FPS";
			case EFrameRateLimit.Unlimited:
				return "無制限";
			default:
				return "60 FPS";
		}
	}

	private void ConfigureNavigation()
	{
		// 背面ウィンドウへフォーカスが逸脱しないよう Explicit ナビゲーションでパネル内に閉じる
		m_NavigationOrder.Clear();
		AddIfNavigable(m_LookSensitivitySlider);
		AddIfNavigable(m_Master?.NavigationTarget);
		AddIfNavigable(m_Se?.NavigationTarget);
		AddIfNavigable(m_Bgm?.NavigationTarget);
		AddIfNavigable(m_FrameRateLimitButton);
		AddIfNavigable(m_CloseButton);

		int count = m_NavigationOrder.Count;
		if (count == 0)
		{
			return;
		}

		for (int i = 0; i < count; i++)
		{
			Selectable current = m_NavigationOrder[i];
			Selectable up = m_NavigationOrder[(i - 1 + count) % count];
			Selectable down = m_NavigationOrder[(i + 1) % count];
			Selectable right = current == m_CloseButton && m_NavigationOrder[0] != m_CloseButton
				? m_NavigationOrder[0]
				: null;

			Navigation nav = new Navigation
			{
				mode = Navigation.Mode.Explicit,
				selectOnUp = up,
				selectOnDown = down,
				selectOnLeft = null,
				selectOnRight = right
			};
			current.navigation = nav;
		}
	}

	private void AddIfNavigable(Selectable selectable)
	{
		if (selectable != null && selectable.gameObject.activeSelf && selectable.IsInteractable())
		{
			m_NavigationOrder.Add(selectable);
		}
	}

	private Selectable ResolveInitialSelectable()
	{
		if (m_LookSensitivitySlider != null &&
			m_LookSensitivitySlider.gameObject.activeInHierarchy &&
			m_LookSensitivitySlider.IsInteractable())
		{
			return m_LookSensitivitySlider;
		}

		for (int i = 0; i < m_NavigationOrder.Count; i++)
		{
			Selectable candidate = m_NavigationOrder[i];
			if (candidate != null && candidate.gameObject.activeInHierarchy && candidate.IsInteractable())
			{
				return candidate;
			}
		}

		return null;
	}

	private void ClearSelectionIfInsidePanel()
	{
		if (EventSystem.current == null)
		{
			return;
		}

		GameObject selected = EventSystem.current.currentSelectedGameObject;
		if (selected != null && (selected == gameObject || selected.transform.IsChildOf(transform)))
		{
			EventSystem.current.SetSelectedGameObject(null);
		}
	}

	/// <summary>
	/// フルスクリーン表示を切り替えます(将来的なScreen連携用)。
	/// </summary>
	public void SetFullscreen(bool isFullscreen)
	{
		// 将来実装: Screen.fullScreenへの反映およびPlayerPrefs保存
	}
}
