using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 観戦カメラの実況文言テンプレート・優先度・クールダウン・チーム表記設定を管理するScriptableObject。
/// </summary>
[CreateAssetMenu(fileName = "SpectatorCommentaryCatalog", menuName = "Game/Spectator Commentary Catalog")]
public sealed class SpectatorCommentaryCatalog : ScriptableObject
{
	private const string m_DefaultRedTeamLabel = "赤チーム";
	private const string m_DefaultBlueTeamLabel = "青チーム";
	private const string m_DefaultRedTeamColorHex = "#FF5555";
	private const string m_DefaultBlueTeamColorHex = "#5588FF";

	[Serializable]
	public sealed class CommentaryTemplateEntry
	{
		public ECommentaryEventType m_EventType;
		public int m_Priority;
		public float m_CooldownSeconds;
		public float m_DisplayDuration;
		[TextArea(2, 4)]
		public string[] m_Templates;
	}

	[Header("チーム表記設定")]
	[SerializeField] private string m_RedTeamLabel;
	[SerializeField] private string m_BlueTeamLabel;
	[SerializeField] private string m_RedTeamColorHex;
	[SerializeField] private string m_BlueTeamColorHex;
	[SerializeField] private bool m_DisableTeamColorTags;

	[Header("イベント別実況テンプレート")]
	[SerializeField] private CommentaryTemplateEntry[] m_Entries;

	private Dictionary<ECommentaryEventType, CommentaryTemplateEntry> m_EntryLookup;
	private bool m_IsLookupDirty = true;

	public string RedTeamLabel => !string.IsNullOrWhiteSpace(m_RedTeamLabel) ? m_RedTeamLabel : m_DefaultRedTeamLabel;
	public string BlueTeamLabel => !string.IsNullOrWhiteSpace(m_BlueTeamLabel) ? m_BlueTeamLabel : m_DefaultBlueTeamLabel;
	public string RedTeamColorHex => !string.IsNullOrWhiteSpace(m_RedTeamColorHex) ? m_RedTeamColorHex : m_DefaultRedTeamColorHex;
	public string BlueTeamColorHex => !string.IsNullOrWhiteSpace(m_BlueTeamColorHex) ? m_BlueTeamColorHex : m_DefaultBlueTeamColorHex;
	public bool UseTeamColorTags => !m_DisableTeamColorTags;

	private void OnEnable()
	{
		m_IsLookupDirty = true;
	}

	private void OnValidate()
	{
		m_IsLookupDirty = true;
	}

	/// <summary>
	/// 指定イベントに対応するテンプレート定義を取得します。
	/// </summary>
	public bool TryGetEntry(ECommentaryEventType eventType, out CommentaryTemplateEntry entry)
	{
		EnsureLookup();
		if (m_EntryLookup.TryGetValue(eventType, out entry) && entry != null && entry.m_Templates != null && entry.m_Templates.Length > 0)
		{
			return true;
		}

		entry = null;
		return false;
	}

	/// <summary>
	/// スポーツ中継風の初期テンプレート一式をアセットへ設定します。
	/// </summary>
	[ContextMenu("スポーツ中継風デフォルト文言を投入")]
	public void PopulateDefaultSportTemplates()
	{
		m_RedTeamLabel = m_DefaultRedTeamLabel;
		m_BlueTeamLabel = m_DefaultBlueTeamLabel;
		m_RedTeamColorHex = m_DefaultRedTeamColorHex;
		m_BlueTeamColorHex = m_DefaultBlueTeamColorHex;
		m_DisableTeamColorTags = false;
		m_Entries = CreateDefaultSportEntries();
		m_IsLookupDirty = true;
	}

	/// <summary>
	/// ランタイム用の標準テンプレート定義配列を生成します。
	/// </summary>
	public static CommentaryTemplateEntry[] CreateDefaultSportEntries()
	{
		return new CommentaryTemplateEntry[]
		{
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.MatchStart,
				m_Priority = 90,
				m_CooldownSeconds = 5.0f,
				m_DisplayDuration = 4.0f,
				m_Templates = new[]
				{
					"試合開始のホイッスル！{team}対{opponent}、空中戦の幕開けです！",
					"キックオフ！赤チーム対青チーム、激しいボールの奪い合いが始まります！",
					"さあ試合開始！空中を制するのはどちらのチームでしょうか！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.TimeRemaining60,
				m_Priority = 80,
				m_CooldownSeconds = 10.0f,
				m_DisplayDuration = 3.5f,
				m_Templates = new[]
				{
					"試合時間は残り1分！勝負は終盤戦へと突入します！",
					"残り60秒！ここからの1点が試合を大きく左右します！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.TimeRemaining30,
				m_Priority = 85,
				m_CooldownSeconds = 10.0f,
				m_DisplayDuration = 3.5f,
				m_Templates = new[]
				{
					"残り30秒！両チームともペースを上げていきます！",
					"残り時間あと30秒！最後まで目の離せない攻防が続きます！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.TimeRemaining10,
				m_Priority = 90,
				m_CooldownSeconds = 10.0f,
				m_DisplayDuration = 3.5f,
				m_Templates = new[]
				{
					"残り10秒！ラストプレーに全力を注ぎます！",
					"試合終了まであと10秒！カウントダウンが迫ります！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.MatchFinishWin,
				m_Priority = 100,
				m_CooldownSeconds = 5.0f,
				m_DisplayDuration = 5.0f,
				m_Templates = new[]
				{
					"試合終了！{team}が{scoreRed}対{scoreBlue}で勝利を収めました！",
					"タイムアップ！{scoreRed}対{scoreBlue}で{team}の勝利です！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.MatchFinishDraw,
				m_Priority = 100,
				m_CooldownSeconds = 5.0f,
				m_DisplayDuration = 5.0f,
				m_Templates = new[]
				{
					"試合終了！{scoreRed}対{scoreBlue}の引き分けに終わりました！",
					"タイムアップ！両チーム譲らず{scoreRed}対{scoreBlue}のドローです！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalFirst,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"先制ゴール！{team}が均衡を破りました！スコアは{scoreRed}対{scoreBlue}！",
					"決まった！{team}が待望の先制点を奪取！({scoreRed}-{scoreBlue})"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalEqualizer,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"同点ゴール！{team}が追いつきました！スコアは{scoreRed}対{scoreBlue}のタイ！",
					"ここで追いついた！{team}の同点弾で振り出しに戻ります！({scoreRed}-{scoreBlue})"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalComeback,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"逆転ゴール！{team}がついに試合をひっくり返しました！({scoreRed}-{scoreBlue})",
					"鮮やかに逆転！{team}がリードを奪います！スコアは{scoreRed}対{scoreBlue}！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalAssisted,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"見事な連携ゴール！パスを繋いで{team}が押し込みました！({scoreRed}-{scoreBlue})",
					"息の合ったパスワークからフィニッシュ！{team}に追加点！({scoreRed}-{scoreBlue})"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalLongShot,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"ロングシュートが突き刺さった！{team}、約{primaryValue}メートルからの一撃！({scoreRed}-{scoreBlue})",
					"遠くから狙い澄ましたシュート！{team}のロングゴールが決まりました！({scoreRed}-{scoreBlue})"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalNormal,
				m_Priority = 100,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 4.2f,
				m_Templates = new[]
				{
					"ゴォール！{team}がゴールを決めました！スコアは{scoreRed}対{scoreBlue}！",
					"決まりました！{team}が得点を重ねます！({scoreRed}-{scoreBlue})",
					"ナイスシュート！{team}に得点が入りました！({scoreRed}-{scoreBlue})"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalReplayStart,
				m_Priority = 95,
				m_CooldownSeconds = 2.0f,
				m_DisplayDuration = 3.5f,
				m_Templates = new[]
				{
					"ただいまの得点シーン、リプレイで振り返りましょう。",
					"ゴールの瞬間をリプレイ映像でお届けします！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.PassChain,
				m_Priority = 50,
				m_CooldownSeconds = 5.0f,
				m_DisplayDuration = 3.0f,
				m_Templates = new[]
				{
					"{team}、これで{primaryValue}連続パス！テンポよくボールを回しています！",
					"リズムよくパスが繋がります！{team}の{primaryValue}連続パス！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.PassCut,
				m_Priority = 60,
				m_CooldownSeconds = 4.0f,
				m_DisplayDuration = 3.0f,
				m_Templates = new[]
				{
					"{team}がパスをカット！攻撃を断ち切りました！",
					"ナイスインターセプト！{team}が相手のパスを読み切りました！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalSave,
				m_Priority = 75,
				m_CooldownSeconds = 4.0f,
				m_DisplayDuration = 3.4f,
				m_Templates = new[]
				{
					"ゴール前でのビッグセーブ！{team}が危機を防ぎました！",
					"間一髪でブロック！{team}の堅い守りがゴールを守り切ります！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.BallSteal,
				m_Priority = 60,
				m_CooldownSeconds = 4.0f,
				m_DisplayDuration = 3.0f,
				m_Templates = new[]
				{
					"ここでボールを奪取！{team}が激しいプレッシャーでマイボールにしました！",
					"スティール成功！{team}が素早くボールを奪い返します！",
					"電撃がヒット！{team}が相手プレイヤーの動きを止めました！",
					"{team}の電撃アクションが命中！主導権を握ります！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.GoalChance,
				m_Priority = 65,
				m_CooldownSeconds = 7.0f,
				m_DisplayDuration = 3.2f,
				m_Templates = new[]
				{
					"{team}がゴール前へ迫ります！シュートチャンス！",
					"ゴール至近距離！{team}、このまま決め切れるか！？"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.BreakawayAttack,
				m_Priority = 58,
				m_CooldownSeconds = 8.0f,
				m_DisplayDuration = 3.2f,
				m_Templates = new[]
				{
					"{team}が相手を振り切って敵陣へ突破！一気にゴールへ迫ります！",
					"ディフェンスを置き去りにした！{team}が独走状態で攻め上がります！"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.AmbientLead,
				m_Priority = 10,
				m_CooldownSeconds = 12.0f,
				m_DisplayDuration = 3.2f,
				m_Templates = new[]
				{
					"現在は{team}がリードする展開。{opponent}の反撃に注目です。",
					"{scoreRed}対{scoreBlue}、{team}がリードを保ったまま試合を進めています。"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.AmbientTied,
				m_Priority = 10,
				m_CooldownSeconds = 12.0f,
				m_DisplayDuration = 3.2f,
				m_Templates = new[]
				{
					"スコアは{scoreRed}対{scoreBlue}の同点。次の1点を取るのはどちらでしょうか。",
					"一進一退の攻防が続いています。両チームとも次のチャンスを窺います。"
				}
			},
			new CommentaryTemplateEntry
			{
				m_EventType = ECommentaryEventType.AmbientFreeBall,
				m_Priority = 10,
				m_CooldownSeconds = 12.0f,
				m_DisplayDuration = 3.0f,
				m_Templates = new[]
				{
					"ボールはフリーの状態！先に確保するのはどちらのチームか！",
					"ルーズボールをめぐり、空中でのポジション争いが続いています。"
				}
			}
		};
	}

	private void EnsureLookup()
	{
		if (!m_IsLookupDirty && m_EntryLookup != null)
		{
			return;
		}

		if (m_EntryLookup == null)
		{
			m_EntryLookup = new Dictionary<ECommentaryEventType, CommentaryTemplateEntry>(24);
		}
		else
		{
			m_EntryLookup.Clear();
		}

		if (m_Entries != null)
		{
			for (int i = 0; i < m_Entries.Length; i++)
			{
				CommentaryTemplateEntry entry = m_Entries[i];
				if (entry != null && entry.m_EventType != ECommentaryEventType.None)
				{
					m_EntryLookup[entry.m_EventType] = entry;
				}
			}
		}

		m_IsLookupDirty = false;
	}
}
