using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 身体と触手の方向差分をAnimatorのブレンドツリーに接続します。
/// </summary>
public static class PlayerAimBlendTreeSynchronizer
{
	public static bool Synchronize(AnimatorController controller, AnimatorState state,
		AnimationClip center, PlayerAimBlendSettings settings)
	{
		ChildMotion[] expected =
		{
			CreateChild(center, Vector2.zero),
			CreateChild(settings.Forward, Vector2.up),
			CreateChild(settings.Backward, Vector2.down),
			CreateChild(settings.Left, Vector2.left),
			CreateChild(settings.Right, Vector2.right)
		};
		return SynchronizeTree(controller, state, "SpecialMoveAimDirectionalBlend", BlendTreeType.SimpleDirectional2D,
			PlayerAimBlendSettings.HorizontalParameter, PlayerAimBlendSettings.VerticalParameter, expected);
	}

	internal static bool SynchronizeAcquisition(AnimatorController controller, AnimatorState state,
		AnimationClip center, AnimationClip forward, AnimationClip backward, AnimationClip left, AnimationClip right)
	{
		if (left != null && right != null)
		{
			ChildMotion[] directions =
			{
				CreateChild(center, Vector2.zero),
				CreateChild(forward, Vector2.up, timeScale: forward.length / center.length),
				CreateChild(backward, Vector2.down, timeScale: backward.length / center.length),
				CreateChild(left, Vector2.left, timeScale: left.length / center.length),
				CreateChild(right, Vector2.right, timeScale: right.length / center.length)
			};
			return SynchronizeTree(controller, state, state.name + "DirectionalBlend", BlendTreeType.SimpleDirectional2D,
				PlayerAimBlendSettings.HorizontalParameter, PlayerAimBlendSettings.VerticalParameter, directions);
		}

		ChildMotion[] expected =
		{
			CreateChild(backward, Vector2.zero, -1f, backward.length / center.length),
			CreateChild(center, Vector2.zero),
			CreateChild(forward, Vector2.zero, 1f, forward.length / center.length)
		};
		return SynchronizeTree(controller, state, state.name + "DirectionalBlend", BlendTreeType.Simple1D,
			PlayerAimBlendSettings.VerticalParameter, null, expected);
	}

	private static bool SynchronizeTree(AnimatorController controller, AnimatorState state, string name, BlendTreeType blendType,
		string parameter, string verticalParameter, ChildMotion[] expected)
	{
		bool changed = EnsureParameter(controller, parameter);
		if (verticalParameter != null) changed |= EnsureParameter(controller, verticalParameter);
		BlendTree tree = state.motion as BlendTree;
		if (tree == null)
		{
			tree = new BlendTree { name = name, hideFlags = HideFlags.HideInHierarchy };
			AssetDatabase.AddObjectToAsset(tree, controller);
			state.motion = tree;
			EditorUtility.SetDirty(state);
			changed = true;
		}
		if (tree.blendType != blendType || tree.blendParameter != parameter ||
			(verticalParameter != null && tree.blendParameterY != verticalParameter) || tree.useAutomaticThresholds)
		{
			tree.blendType = blendType;
			tree.blendParameter = parameter;
			if (verticalParameter != null) tree.blendParameterY = verticalParameter;
			tree.useAutomaticThresholds = false;
			changed = true;
		}
		ChildMotion[] children = tree.children;
		bool childrenChanged = children.Length != expected.Length;
		if (!childrenChanged)
		{
			for (int index = 0; index < children.Length; index++)
			{
				childrenChanged |= children[index].motion != expected[index].motion ||
					children[index].position != expected[index].position || children[index].threshold != expected[index].threshold ||
					children[index].timeScale != expected[index].timeScale || children[index].cycleOffset != 0f || children[index].mirror;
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

	private static ChildMotion CreateChild(AnimationClip clip, Vector2 position, float threshold = 0f, float timeScale = 1f)
	{
		return new ChildMotion { motion = clip, position = position, threshold = threshold, timeScale = timeScale };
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
