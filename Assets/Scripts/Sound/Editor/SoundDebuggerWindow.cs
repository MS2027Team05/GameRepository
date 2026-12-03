using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>この端末の再生中の音を一覧にし、設定アセットとScene上の音源を直接選択できます。</summary>
	/// <remarks>履歴は直近64件を保持します。表示の更新はEditorのInspector更新に合わせます。</remarks>
	[InitializeOnLoad]
	internal sealed class SoundDebuggerWindow : EditorWindow
	{
		private static readonly Queue<string> m_History = new Queue<string>(64);
		private readonly List<AudioSource> m_Sources = new List<AudioSource>();
		private Vector2 m_Scroll;
		private string m_Search = string.Empty;
		private bool m_Details;
		private ulong? m_SelectedEar;
		private bool m_ShowHistory;
		private bool m_SpatialOnly;

		static SoundDebuggerWindow()
		{
			SoundManager.PlaybackReported += Record;
			EditorApplication.playModeStateChanged += state =>
			{
				if (state == PlayModeStateChange.ExitingEditMode)
				{
					m_History.Clear();
				}
			};
		}

		private static void Record(SoundData data, string message)
		{
			if (m_History.Count == 64)
			{
				m_History.Dequeue();
			}
			m_History.Enqueue($"{Time.unscaledTime:F1} 秒  {data.name}  {message}");
		}

		[MenuItem("Tools/Sound/Sound Debugger")]
		private static void Open() => GetWindow<SoundDebuggerWindow>("Sound Debugger");

		private static void DrawGain(string label, float value, System.Action<float> apply)
		{
			EditorGUI.BeginChangeCheck();
			float gain = EditorGUILayout.Slider(label, value, 0f, 1f);
			if (EditorGUI.EndChangeCheck())
			{
				apply(gain);
			}
		}

		private void OnInspectorUpdate() => Repaint();

		private void OnGUI()
		{
			SoundGizmoDrawer.DrawControls();
			var manager = SoundManager.Instance;
			if (manager == null)
			{
				EditorGUILayout.HelpBox("GameSceneでSoundManagerが起動すると、この端末の再生状態を表示します。", MessageType.Info);
				return;
			}
			var network = Unity.Netcode.NetworkManager.Singleton;
			var match = MatchManager.Instance;
			if (network != null && network.IsServer && match != null && match.IsSpawned)
			{
				using (new EditorGUILayout.HorizontalScope())
				{
					if (GUILayout.Toggle(!m_SelectedEar.HasValue, "ローカル詳細", EditorStyles.miniButton)) m_SelectedEar = null;
					foreach (ulong id in network.ConnectedClientsIds)
					{
						string label = $"Player {id}";
						var profiles = SessionPlayerDataStore.Instance;
						if (profiles != null && profiles.GetAllPlayerData().TryGetValue(id, out var player))
						{
							label = $"{player.PlayerName} ({id})";
						}
						if (GUILayout.Toggle(m_SelectedEar == id, label, EditorStyles.miniButton)) m_SelectedEar = id;
					}
				}
				if (m_SelectedEar.HasValue && network.ConnectedClients.ContainsKey(m_SelectedEar.Value))
				{
					EditorGUILayout.HelpBox(match.InspectPlayerAudio(m_SelectedEar.Value), MessageType.Info);
					EditorGUILayout.LabelField("音量は各端末の再生状態と距離からの推定です。");
					return;
				}
				m_SelectedEar = null;
			}
			DrawGain("全体音量", SoundMixerController.Master, SoundMixerController.SetMaster);
			DrawGain("BGM音量", SoundMixerController.Bgm, SoundMixerController.SetBgm);
			DrawGain("SE音量", SoundMixerController.Se, SoundMixerController.SetSe);
			m_Search = EditorGUILayout.TextField("音名・クリップ検索", m_Search);
			m_Details = EditorGUILayout.Toggle("詳細表示", m_Details);
			m_SpatialOnly = EditorGUILayout.Toggle("3D音のみ", m_SpatialOnly);
			manager.GetComponentsInChildren<AudioSource>(m_Sources);
			int active = 0;
			foreach (AudioSource source in m_Sources)
			{
				if (source.clip != null)
				{
					active++;
				}
			}
			var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
			int count = 0;
			AudioListener listener = null;
			foreach (var item in listeners)
			{
				if (item.isActiveAndEnabled)
				{
					count++;
					listener = item;
				}
			}
			EditorGUILayout.LabelField($"使用中 {active} / 確保済み {m_Sources.Count}   有効なListener {count}");
			if (count != 1)
			{
				EditorGUILayout.HelpBox("この端末で有効なListenerの数を確認してください。", MessageType.Warning);
			}
			m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
			foreach (var source in m_Sources)
			{
				if (source.clip == null || (m_SpatialOnly && source.spatialBlend <= 0f) ||
					!manager.TryInspect(source, out var data, out var target, out var handle))
				{
					continue;
				}
				if (!(data.name + " " + source.clip.name).Contains(m_Search, System.StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
				{
					EditorGUILayout.LabelField(data.name, $"{(source.isPlaying ? "再生中" : "停止中")} / {(source.loop ? "ループ" : "単発")} / 素材 ×{manager.GetClipGain(handle):F2} / AudioSource {source.volume:F2}");
					if (m_Details)
					{
						EditorGUILayout.LabelField($"Clip {source.clip.name}   {source.time:F2} 秒   Pitch {source.pitch:F2}   優先度 {source.priority}");
						EditorGUILayout.LabelField($"座標 {source.transform.position}   減衰 {source.rolloffMode}   距離範囲 {source.minDistance:F1} ～ {source.maxDistance:F1}");
						EditorGUILayout.LabelField($"出力 {source.outputAudioMixerGroup?.name ?? "標準"}   追従 {target?.name ?? "なし"}   仮想化 {source.isVirtual}");
						if (source.TryGetComponent(out OcclusionProcessor occlusion) && source.spatialBlend > 0f)
						{
							EditorGUILayout.LabelField("遮蔽判定", occlusion.IsBlocked ? "壁あり" : "遮蔽なし");
						}
						if (count == 1 && source.spatialBlend > 0f)
						{
							EditorGUILayout.LabelField($"Listenerまで {Vector3.Distance(source.transform.position, listener.transform.position):F1} m");
						}
					}
					using (new EditorGUILayout.HorizontalScope())
					{
						if (GUILayout.Button("設定を編集"))
						{
							Selection.activeObject = data;
						}
						if (GUILayout.Button("Sceneで選択"))
						{
							Selection.activeGameObject = source.gameObject;
							SceneView.lastActiveSceneView?.FrameSelected();
						}
						if (GUILayout.Button("停止"))
						{
							manager.Stop(handle);
						}
					}
				}
			}
			m_ShowHistory = EditorGUILayout.Foldout(m_ShowHistory, "再生履歴・警告");
			if (m_ShowHistory)
			{
				foreach (string entry in m_History)
				{
					EditorGUILayout.LabelField(entry);
				}
			}
			EditorGUILayout.EndScrollView();
		}
	}
}
