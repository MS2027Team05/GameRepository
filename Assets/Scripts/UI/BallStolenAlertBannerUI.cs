using DG.Tweening;
using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ボールが相手チームに奪取された(電撃で引き剥がされた)瞬間、奪取された側チームのHUDに警告バナーを表示します。
/// メイン文字とずらし影文字の2層TMP構成で、固定色・チームカラーの切り替えに対応します。
/// </summary>
public sealed class BallStolenAlertBannerUI : MonoBehaviour
{
	private const string m_DefaultAlertMessage = "ボールが奪取された！";
	private const string m_TeammateAlertPrefix = "味方の";
	private const string m_DefaultTeammateAlertMessage = "味方のボールが奪取された！";
	private const float m_DefaultShowDuration = 0.22f;
	private const float m_DefaultHoldDuration = 1.4f;
	private const float m_DefaultFadeOutDuration = 0.35f;
	private const float m_DefaultPunchScale = 0.12f;

	[Header("表示対象参照")]
	[SerializeField] private GameObject m_BannerRoot;
	[SerializeField] private RectTransform m_AnimationTarget;
	[SerializeField] private CanvasGroup m_CanvasGroup;
	[SerializeField] private TMP_Text m_MainText;
	[SerializeField] private TMP_Text m_ShadowText;

	[Header("文言設定")]
	[Tooltip("自身がボールを奪取された時に表示する文言です(未設定時は既定文言)。")]
	[SerializeField] private string m_AlertMessage;
	[Tooltip("味方がボールを奪取された時に表示する文言です(未設定時は「味方の」+自身用文言)。")]
	[SerializeField] private string m_TeammateAlertMessage;

	[Header("色設定(固定色 / チームカラーの切り替え)")]
	[Tooltip("有効時、メインテキストに被奪取チームのカラーを使用します")]
	[SerializeField] private bool m_UseTeamColorForMainText;
	[Tooltip("有効時、背面影テキストに被奪取チームのカラーを使用します")]
	[SerializeField] private bool m_UseTeamColorForShadow;
	[SerializeField] private Color m_FixedMainColor;
	[SerializeField] private Color m_FixedShadowColor;
	[SerializeField] private Color m_RedTeamColor;
	[SerializeField] private Color m_BlueTeamColor;

	[Header("アニメーション設定")]
	[SerializeField] private float m_ShowDuration;
	[SerializeField] private float m_HoldDuration;
	[SerializeField] private float m_FadeOutDuration;
	[SerializeField] private float m_PunchScale;

	private Sequence m_ActiveSequence;
	private MatchManager m_SubscribedMatchManager;

	private void Awake()
	{
		DisableRaycastTargets();
		HideImmediate();
	}

	private void OnEnable()
	{
		BallController.BallStolenAlertClient += HandleBallStolenAlertClient;
		TrySubscribeMatchManager();
	}

	private void Update()
	{
		if (m_SubscribedMatchManager != MatchManager.Instance)
		{
			TrySubscribeMatchManager();
		}
	}

	private void OnDisable()
	{
		BallController.BallStolenAlertClient -= HandleBallStolenAlertClient;
		UnsubscribeMatchManager();
		KillSequence();
	}

	private void OnDestroy()
	{
		KillSequence();
	}

	private void DisableRaycastTargets()
	{
		if (m_MainText != null)
		{
			m_MainText.raycastTarget = false;
		}

		if (m_ShadowText != null)
		{
			m_ShadowText.raycastTarget = false;
		}
	}

	private void TrySubscribeMatchManager()
	{
		if (MatchManager.Instance == null)
		{
			return;
		}

		if (m_SubscribedMatchManager == MatchManager.Instance)
		{
			return;
		}

		UnsubscribeMatchManager();
		m_SubscribedMatchManager = MatchManager.Instance;
		m_SubscribedMatchManager.MatchStateChanged += HandleMatchStateChanged;
		HandleMatchStateChanged(m_SubscribedMatchManager.MatchState);
	}

	private void UnsubscribeMatchManager()
	{
		if (m_SubscribedMatchManager != null)
		{
			m_SubscribedMatchManager.MatchStateChanged -= HandleMatchStateChanged;
			m_SubscribedMatchManager = null;
		}
	}

	private void HandleMatchStateChanged(MatchManager.EMatchState state)
	{
		if (state != MatchManager.EMatchState.Playing)
		{
			HideImmediate();
		}
	}

	private void HandleBallStolenAlertClient(ulong victimClientId, ETeamType victimTeam, ETeamType stealerTeam)
	{
		if (MatchManager.Instance == null ||
			!MatchManager.Instance.IsSpawned ||
			MatchManager.Instance.MatchState != MatchManager.EMatchState.Playing)
		{
			return;
		}

		if (SpectatorDisplayManager.IsLocalSpectator)
		{
			return;
		}

		ETeamType localTeam = ResolveLocalPlayerTeam();
		if (localTeam != ETeamType.Red && localTeam != ETeamType.Blue)
		{
			return;
		}

		// 奪取された側(本人およびその味方)の画面にのみ表示する
		if (localTeam != victimTeam)
		{
			return;
		}

		NetworkManager networkManager = NetworkManager.Singleton;
		bool isLocalPlayerVictim = networkManager != null &&
			networkManager.IsListening &&
			networkManager.LocalClientId == victimClientId;
		ShowBanner(victimTeam, isLocalPlayerVictim);
	}

	private ETeamType ResolveLocalPlayerTeam()
	{
		NetworkManager networkManager = NetworkManager.Singleton;
		if (networkManager == null || !networkManager.IsListening || networkManager.LocalClient == null)
		{
			return ETeamType.None;
		}

		NetworkObject playerObject = networkManager.LocalClient.PlayerObject;
		if (playerObject == null)
		{
			return ETeamType.None;
		}

		PlayerNetworkProfile profile = playerObject.GetComponentInChildren<PlayerNetworkProfile>(true);
		return profile != null ? profile.Team : ETeamType.None;
	}

	private string ResolveAlertMessage(bool isLocalPlayerVictim)
	{
		if (isLocalPlayerVictim)
		{
			return string.IsNullOrEmpty(m_AlertMessage) ? m_DefaultAlertMessage : m_AlertMessage;
		}

		if (!string.IsNullOrEmpty(m_TeammateAlertMessage))
		{
			return m_TeammateAlertMessage;
		}

		if (!string.IsNullOrEmpty(m_AlertMessage))
		{
			return m_AlertMessage.StartsWith(m_TeammateAlertPrefix, System.StringComparison.Ordinal)
				? m_AlertMessage
				: string.Concat(m_TeammateAlertPrefix, m_AlertMessage);
		}

		return m_DefaultTeammateAlertMessage;
	}

	private void ShowBanner(ETeamType victimTeam, bool isLocalPlayerVictim)
	{
		string message = ResolveAlertMessage(isLocalPlayerVictim);
		Color teamColor = victimTeam == ETeamType.Red ? m_RedTeamColor : m_BlueTeamColor;
		Color mainColor = m_UseTeamColorForMainText ? teamColor : m_FixedMainColor;
		Color shadowColor = m_UseTeamColorForShadow ? teamColor : m_FixedShadowColor;

		if (m_ShadowText != null)
		{
			m_ShadowText.text = message;
			m_ShadowText.color = shadowColor;
		}

		if (m_MainText != null)
		{
			m_MainText.text = message;
			m_MainText.color = mainColor;
		}

		KillSequence();

		if (m_BannerRoot != null)
		{
			m_BannerRoot.SetActive(true);
		}

		if (m_CanvasGroup != null)
		{
			m_CanvasGroup.alpha = 0.0f;
		}

		if (m_AnimationTarget != null)
		{
			m_AnimationTarget.localScale = Vector3.one * 0.86f;
		}

		float showDuration = m_ShowDuration > 0.0f ? m_ShowDuration : m_DefaultShowDuration;
		float holdDuration = m_HoldDuration > 0.0f ? m_HoldDuration : m_DefaultHoldDuration;
		float fadeOutDuration = m_FadeOutDuration > 0.0f ? m_FadeOutDuration : m_DefaultFadeOutDuration;
		float punchScale = m_PunchScale > 0.0f ? m_PunchScale : m_DefaultPunchScale;

		m_ActiveSequence = DOTween.Sequence();
		if (m_CanvasGroup != null)
		{
			m_ActiveSequence.Append(m_CanvasGroup.DOFade(1.0f, showDuration).SetEase(Ease.OutQuad));
		}

		if (m_AnimationTarget != null)
		{
			m_ActiveSequence.Join(m_AnimationTarget.DOScale(Vector3.one, showDuration).SetEase(Ease.OutBack));
			m_ActiveSequence.Append(
				m_AnimationTarget.DOPunchScale(
					new Vector3(punchScale, punchScale, 0.0f),
					0.18f,
					4,
					0.6f));
		}

		m_ActiveSequence.AppendInterval(holdDuration);

		if (m_CanvasGroup != null)
		{
			m_ActiveSequence.Append(m_CanvasGroup.DOFade(0.0f, fadeOutDuration).SetEase(Ease.InQuad));
		}

		m_ActiveSequence.OnComplete(() =>
		{
			if (m_BannerRoot != null)
			{
				m_BannerRoot.SetActive(false);
			}
		});
		m_ActiveSequence.SetLink(gameObject);
	}

	private void HideImmediate()
	{
		KillSequence();

		if (m_CanvasGroup != null)
		{
			m_CanvasGroup.alpha = 0.0f;
		}

		if (m_AnimationTarget != null)
		{
			m_AnimationTarget.localScale = Vector3.one;
		}

		if (m_BannerRoot != null)
		{
			m_BannerRoot.SetActive(false);
		}
	}

	private void KillSequence()
	{
		if (m_ActiveSequence != null && m_ActiveSequence.IsActive())
		{
			m_ActiveSequence.Kill(false);
		}
		m_ActiveSequence = null;
	}
}
