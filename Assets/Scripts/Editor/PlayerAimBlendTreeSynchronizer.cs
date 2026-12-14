using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 身体側の通常待機だけを方向ブレンドにし、所持用待機と触手は変更しません。
/// </summary>
public static class PlayerAimBlendTreeSynchronizer
{
	public static bool Synchronize(AnimatorController controller, AnimatorState state,
		AnimationClip center, PlayerAimBlendSettings settings)
	{
		bool changed = EnsureParameter(controller, PlayerAimBlendSettings.HorizontalParameter);
		changed |= EnsureParameter(controller, PlayerAimBlendSettings.VerticalParameter);
		BlendTree tree = state.motion as BlendTree;
		if (tree == null)
		{
			tree = new BlendTree { name = "SpecialMoveAimDirectionalBlend", hideFlags = HideFlags.HideInHierarchy };
			AssetDatabase.AddObjectToAsset(tree, controller);
			state.motion = tree;
			EditorUtility.SetDirty(state);
			changed = true;
		}
		if (tree.blendType != BlendTreeType.SimpleDirectional2D ||
			tree.blendParameter != PlayerAimBlendSettings.HorizontalParameter ||
			tree.blendParameterY != PlayerAimBlendSettings.VerticalParameter || tree.useAutomaticThresholds)
		{
			tree.blendType = BlendTreeType.SimpleDirectional2D;
			tree.blendParameter = PlayerAimBlendSettings.HorizontalParameter;
			tree.blendParameterY = PlayerAimBlendSettings.VerticalParameter;
			tree.useAutomaticThresholds = false;
			changed = true;
		}
		ChildMotion[] expected =
		{
			CreateChild(center, Vector2.zero),
			CreateChild(settings.Forward, Vector2.up),
			CreateChild(settings.Backward, Vector2.down),
			CreateChild(settings.Left, Vector2.left),
			CreateChild(settings.Right, Vector2.right)
		};
		ChildMotion[] children = tree.children;
		bool childrenChanged = children.Length != expected.Length;
		if (!childrenChanged)
		{
			for (int index = 0; index < children.Length; index++)
			{
				childrenChanged |= children[index].motion != expected[index].motion ||
					children[index].position != expected[index].position ||
					children[index].timeScale != 1f || children[index].cycleOffset != 0f || children[index].mirror;
			}
		}
		if (childrenChanged)
		{
			tree.children = expected;
			changed = true;
		}
		if (changed) EditorUtility.SetDirty(tree);
		return changed;
	}

	private static ChildMotion CreateChild(AnimationClip clip, Vector2 position)
	{
		return new ChildMotion { motion = clip, position = position, timeScale = 1f };
	}

	private static bool EnsureParameter(AnimatorController controller, string name)
	{
		AnimatorControllerParameter[] parameters = controller.parameters;
		for (int index = 0; index < parameters.Length; index++)
		{
			if (parameters[index].name != name) continue;
			if (parameters[index].type == AnimatorControllerParameterType.Float) return false;
			parameters[index].type = AnimatorControllerParameterType.Float;
			controller.parameters = parameters;
			return true;
		}
		controller.AddParameter(name, AnimatorControllerParameterType.Float);
		return true;
	}
}
