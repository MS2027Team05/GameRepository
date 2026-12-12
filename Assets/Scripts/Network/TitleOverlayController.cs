using System;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// LobbySceneの最前面に重畳され、体験者向けのタイトル演出(START/設定/QUIT)を管理するクラス。
/// STARTボタン押下やUIInputReceiver等からの入力により、自端末ローカルのみタイトル表示を解除してキャラクリ画面へ遷移させます。
/// </summary>
public class TitleOverlayController : MonoBehaviour
{
	[Header("パネルルート参照")]
	[SerializeField] private GameObject m_OverlayRoot;
	[SerializeField] private SettingsPanelController m_SettingsPanel;

	[Header("UI入力レシーバー参照(未設定時は同一オブジェクトから自動取得)")]
	[SerializeField] private UIInputReceiver m_UIInputReceiver;

	[Header("ボタン・テキストUI参照")]
	[SerializeField] private Button m_StartButton;
	[SerializeField] private Button m_SettingsButton;
	[SerializeField] private Button m_QuitButton;
	[SerializeField] private TextMeshProUGUI m_PressPromptText;

	public event Action OnTitleDismissed;
	public event Action OnTitleShown;

	private CanvasGroup m_OverlayCanvasGroup;
	private bool m_IsTitleActive;
	private bool m_IsSettingsOpen;

	public bool IsTitleActive { get => m_IsTitleActive; }

	private void Awake()
	{
		if (m_UIInputReceiver == null)
		{
			m_UIInputReceiver = GetComponent<UIInputReceiver>();
		}

		if (m_OverlayRoot != null)
		{
			m_OverlayCanvasGroup = m_OverlayRoot.GetComponent<CanvasGroup>();
			if (m_OverlayCanvasGroup == null)
			{
				m_OverlayCanvasGroup = m_OverlayRoot.AddComponent<CanvasGroup>();
			}
		}

		SetupButtonListeners();
	}

	private void OnEnable()
	{
		if (m_UIInputReceiver != null)
		{
			m_UIInputReceiver.OnCancelPressed += HandleCancelPressed;
		}
	}

	private void OnDisable()
	{
		if (m_UIInputReceiver != null)
		{
			m_UIInputReceiver.OnCancelPressed -= HandleCancelPressed;
		}
	}

	private void Start()
	{
		ShowTitle();

		if (m_SettingsPanel != null)
		{
			m_SettingsPanel.Close();
			m_SettingsPanel.OnClosed += HandleSettingsClosed;
		}
	}

	private void OnDestroy()
	{
		if (m_SettingsPanel != null)
		{
			m_SettingsPanel.OnClosed -= HandleSettingsClosed;
		}
	}

	private void SetupButtonListeners()
	{
		if (m_StartButton != null)
		{
			m_StartButton.onClick.AddListener(DismissTitle);
		}

		if (m_SettingsButton != null)
		{
			m_SettingsButton.onClick.AddListener(OpenSettings);
		}

		if (m_QuitButton != null)
		{
			m_QuitButton.onClick.AddListener(QuitGame);
		}
	}

	/// <summary>
	/// タイトル表示を解除し、キャラクリ画面へ移行します。
	/// </summary>
	public void DismissTitle()
	{
		m_IsTitleActive = false;
		m_IsSettingsOpen = false;
		SetOverlayInteractable(true);
		if (m_OverlayRoot != null)
		{
			m_OverlayRoot.SetActive(false);
		}

		OnTitleDismissed?.Invoke();
	}

	/// <summary>
	/// タイトル表示をアクティブにします(キャラクリ画面から戻る時やゲーム終了後リセット等で利用)。
	/// </summary>
	public void ShowTitle()
	{
		m_IsTitleActive = true;
		m_IsSettingsOpen = false;
		SetOverlayInteractable(true);
		if (m_OverlayRoot != null)
		{
			m_OverlayRoot.SetActive(true);
		}

		OnTitleShown?.Invoke();
	}

	/// <summary>
	/// 設定パネルを開きます。
	/// </summary>
	public void OpenSettings()
	{
		if (m_SettingsPanel == null)
		{
			return;
		}

		m_IsSettingsOpen = true;
		SetOverlayInteractable(false);
		m_SettingsPanel.Open();
	}

	private void HandleSettingsClosed()
	{
		m_IsSettingsOpen = false;
		SetOverlayInteractable(true);

		if (m_IsTitleActive && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null)
		{
			Button fallback = m_SettingsButton != null ? m_SettingsButton : m_StartButton;
			if (fallback != null && fallback.gameObject.activeInHierarchy && fallback.IsInteractable())
			{
				EventSystem.current.SetSelectedGameObject(fallback.gameObject);
			}
		}
	}

	private void HandleCancelPressed()
	{
		if (!m_IsTitleActive || !m_IsSettingsOpen)
		{
			return;
		}

		if (m_SettingsPanel != null && m_SettingsPanel.gameObject.activeSelf)
		{
			m_SettingsPanel.Close();
		}
	}

	private void SetOverlayInteractable(bool interactable)
	{
		if (m_OverlayCanvasGroup == null)
		{
			return;
		}

		// 設定パネルがオーバーレイ配下に置かれている場合は操作不能にしない
		if (!interactable && m_SettingsPanel != null && m_OverlayRoot != null && m_SettingsPanel.transform.IsChildOf(m_OverlayRoot.transform))
		{
			return;
		}

		m_OverlayCanvasGroup.interactable = interactable;
		m_OverlayCanvasGroup.blocksRaycasts = interactable;
	}

	/// <summary>
	/// ゲームを終了します。
	/// </summary>
	public void QuitGame()
	{
#if UNITY_EDITOR
		UnityEditor.EditorApplication.isPlaying = false;
#else
		Application.Quit();
#endif
	}
}
