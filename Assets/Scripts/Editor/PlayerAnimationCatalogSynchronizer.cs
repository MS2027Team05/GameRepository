using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 共通カタログを正として、Animatorステートの実際のクリップ参照も一致させます。
/// </summary>
[InitializeOnLoad]
public static class PlayerAnimationCatalogSynchronizer
{
	private static bool m_Pending;
	static PlayerAnimationCatalogSynchronizer()
	{
		PlayerAnimationCatalog.Validated += QueueCatalog;
		PlayerAimBlendSettings.Validated += Queue;
		EditorApplication.projectChanged += Queue;
		Queue();
	}
	private static void QueueCatalog(PlayerAnimationCatalog catalog) => Queue();
	private static void Queue()
	{
		if (m_Pending) return;
		m_Pending = true; EditorApplication.delayCall += SynchronizeAll;
	}
	private static void SynchronizeAll()
	{
		m_Pending = false;
		if (EditorApplication.isCompiling || EditorApplication.isUpdating) { Queue(); return; }
		if (EditorApplication.isPlayingOrWillChangePlaymode) return;
		foreach (string guid in AssetDatabase.FindAssets("t:PlayerAnimationCatalog"))
			Synchronize(AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>(AssetDatabase.GUIDToAssetPath(guid)));
	}
	public static void Synchronize(PlayerAnimationCatalog catalog)
	{
		if (catalog == null || catalog.Animations == null) return;
		SynchronizeController(catalog.BodyController as AnimatorController, catalog, false);
		SynchronizeController(catalog.TentacleController as AnimatorController, catalog, true);
	}
	private static void SynchronizeController(AnimatorController controller, PlayerAnimationCatalog catalog, bool tentacle)
	{
		if (controller == null) return;
		bool changed = false;
		foreach (AnimatorControllerLayer layer in controller.layers)
			changed |= SynchronizeStates(controller, layer.stateMachine, layer.name + ".", catalog, tentacle);
		if (changed) { EditorUtility.SetDirty(controller); AssetDatabase.SaveAssetIfDirty(controller); }
	}
	private static bool SynchronizeStates(AnimatorController controller, AnimatorStateMachine machine, string prefix, PlayerAnimationCatalog catalog, bool tentacle)
	{
		bool changed = false;
		foreach (ChildAnimatorState child in machine.states)
		{
			string path = prefix + child.state.name;
			foreach (PlayerAnimationDefinition definition in catalog.Animations)
			{
				if (definition == null) continue;
				bool ball = false;
				AnimationClip clip;
				if (path == (tentacle ? definition.TentacleState : definition.BodyState))
					clip = tentacle ? definition.TentacleClip : definition.BodyClip;
				else if (path == (tentacle ? definition.BallTentacleState : definition.BallBodyState))
				{
					ball = true;
					clip = tentacle ? definition.BallTentacleClip : definition.BallBodyClip;
				}
				else continue;
				if (!ball && clip != null && definition.TryGetAcquisitionBlend(tentacle, out AnimationClip forward, out AnimationClip backward))
				{
					var (left, right) = definition.GetAcquisitionSideClips(tentacle);
					changed |= PlayerAimBlendTreeSynchronizer.SynchronizeAcquisition(controller, child.state, clip, forward, backward, left, right);
					break;
				}
				if (definition.Animation == EPlayerAnimation.SpecialMoveStandby && clip != null)
				{
					PlayerAimBlendSettings blendSettings = catalog.GetAimBlendSettings(tentacle, ball);
					if (blendSettings != null && blendSettings.IsConfigured)
					{
						changed |= PlayerAimBlendTreeSynchronizer.Synchronize(controller, child.state, clip, blendSettings);
						break;
					}
				}
				if (child.state.motion != clip) { child.state.motion = clip; changed = true; }
				break;
			}
		}
		foreach (ChildAnimatorStateMachine child in machine.stateMachines)
			changed |= SynchronizeStates(controller, child.stateMachine, prefix + child.stateMachine.name + ".", catalog, tentacle);
		return changed;
	}
}
