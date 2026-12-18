using UnityEditor;
using UnityEngine;

namespace SoundSystem
{
	/// <summary>再生中の音源・距離・追従先・ListenerをSceneビューに表示します。</summary>
	internal static class SoundGizmoDrawer
	{
		private enum EDisplay { 選択中, 全音源, 非表示 }
		private static EDisplay m_Display = EDisplay.全音源;
		private static bool m_Ranges = true;
		private static bool m_Names = true;
		private static bool m_Targets = true;
		private static bool m_Listeners = true;

		internal static void DrawControls()
		{
			EditorGUI.BeginChangeCheck();
			m_Display = (EDisplay)EditorGUILayout.EnumPopup("Sceneでの表示", m_Display);
			using (new EditorGUILayout.HorizontalScope())
			{
				m_Ranges = GUILayout.Toggle(m_Ranges, "減衰範囲");
				m_Names = GUILayout.Toggle(m_Names, "音名");
				m_Targets = GUILayout.Toggle(m_Targets, "追従先");
				m_Listeners = GUILayout.Toggle(m_Listeners, "Listener");
			}
			if (EditorGUI.EndChangeCheck())
			{
				SceneView.RepaintAll();
			}
		}

		[DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
		private static void DrawListener(AudioListener listener, GizmoType type)
		{
			if (!Application.isPlaying || !m_Listeners || m_Display == EDisplay.非表示 || !listener.isActiveAndEnabled)
			{
				return;
			}
			var origin = listener.transform;
			using (new Handles.DrawingScope(Color.green))
			{
				Handles.ArrowHandleCap(0, origin.position, origin.rotation, HandleUtility.GetHandleSize(origin.position), EventType.Repaint);
				Handles.Label(origin.position, "Listener");
				var manager = SoundManager.Instance;
				if (manager == null)
				{
					return;
				}
				foreach (Transform child in manager.transform)
				{
					if ((m_Display == EDisplay.全音源 || Selection.activeTransform == child) &&
						child.TryGetComponent(out AudioSource source) && source.clip != null && source.spatialBlend > 0f)
					{
						Color line = child.TryGetComponent(out OcclusionProcessor occlusion) && occlusion.IsBlocked ? Color.red : Color.green;
						using (new Handles.DrawingScope(line))
						{
							Handles.DrawDottedLine(origin.position, child.position, 4f);
						}
					}
				}
			}
		}

		[DrawGizmo(GizmoType.Selected | GizmoType.NonSelected)]
		private static void DrawSelectedSource(AudioSource source, GizmoType gizmoType)
		{
			if (m_Display == EDisplay.非表示 || (m_Display == EDisplay.選択中 && (gizmoType & GizmoType.Selected) == 0) ||
				source.clip == null || source.spatialBlend <= 0f || source.transform.parent == null ||
				!source.transform.parent.TryGetComponent<SoundManager>(out var manager) ||
				manager != SoundManager.Instance || !manager.TryInspect(source, out var data, out var target, out _))
			{
				return;
			}

			Vector3 position = source.transform.position;
			Color color = Gizmos.color;
			Gizmos.color = Color.cyan;
			Gizmos.DrawSphere(position, HandleUtility.GetHandleSize(position) * 0.05f);
			if (m_Ranges)
			{
				Gizmos.DrawWireSphere(position, source.minDistance);
				Gizmos.color = Color.yellow;
				Gizmos.DrawWireSphere(position, source.maxDistance);
			}
			if (m_Names)
			{
				Handles.Label(position, data.name);
			}
			if (m_Targets && target != null)
			{
				Gizmos.DrawWireCube(target.position, Vector3.one * HandleUtility.GetHandleSize(position) * 0.15f);
				Gizmos.DrawLine(position, target.position);
			}
			Gizmos.color = color;
		}
	}
}
