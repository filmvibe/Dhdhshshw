using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class Template : ScriptableObject
	{
		[Serializable]
		public class TemplateMesh
		{
			public Mesh mesh;

			public float distance = 3f;

			public int blendshapeVertexCount;

			public bool highQualityAnimations;
		}

		[Serializable]
		public class AnimationEvent
		{
			public string name;

			public int localTriggerFrame;
		}

		[Serializable]
		public class AnimationData
		{
			public string name;

			public int start;

			public int end;

			public AnimationEvent[] animationEvents;

			public bool allowLookTarget;

			public bool allowMovement;

			public bool cluster;
		}

		[Serializable]
		public class PlayNode
		{
			public int animationIndex;

			public int[] nextNodes;
		}

		[Serializable]
		public class MotionSet
		{
			public string idleAnimationName;

			public string walkAnimationName;

			public string runAnimationName;
		}

		[Serializable]
		public class BlendshapeSet
		{
			public string name;

			public string[] blendshapeNames;
		}

		public SpawnGroup[] spawnGroups;

		public Texture2D texture;

		public Material material;

		public Faction faction;

		public AnimationData[] animations;

		public BlendshapeSet[] blendshapeSets = new BlendshapeSet[4];

		public bool disableAnimations;

		public List<TemplateMesh> templateMeshes = new List<TemplateMesh>
		{
			new TemplateMesh
			{
				distance = 3f
			}
		};

		public bool chunkCullable;

		public bool bigObject;

		public float minOcclusionDistance = 10f;

		public float lookTargetLerpSpeed = 8f;

		public float lookTargetStateChangeSpeed = 0.05f;

		public int boneCount = 64;

		public int frameCount = 300;

		public int rootBoneIndex;

		public int lookAtBoneIndex;

		public int lookAtBoneChildBoneEndIndex = -1;

		public Vector3 lookAtBoneBindPos = Vector3.zero;

		public PlayNode[] playGraph;

		public int idleAnimationCount = 2;

		[Range(0f, 1f)]
		public float idleAnimationProbability = 0.05f;

		public MotionSet[] motionSets;

		public string[] animationIdleAnimations = new string[0];

		public AudioGroup[] audioGroups = new AudioGroup[AudioGroupCount];

		public AudioGroup pickupAudioGroup;

		public AudioGroup throwAudioGroup;

		public Animator carryProxy;

		[Header("Movement")]
		[Range(0f, 3f)]
		public byte speedIndex;

		public float minWalkSpeed = 1f;

		public float minRunSpeed = 4f;

		[Range(1f, 15f)]
		public byte startHealth = 10;

		public bool startHungry;

		[Tooltip("Used for max combat enemy distance and commands.")]
		[SerializeField]
		public float maxCommandDistance = 10f;

		public string blendshapePhonemeA;

		public string blendshapePhonemeE;

		public string blendshapePhonemeO;

		public string[] animationsByType = new string[AnimationCount];

		public static int AudioGroupCount => Enum.GetValues(typeof(AudioGroupEnum)).Length;

		public static int AnimationCount => Enum.GetValues(typeof(AnimationEnum)).Length;

		private void OnValidate()
		{
			EnsureAudioGroups();
			EnsureAnimationsByType();
		}

		public void EnsureAudioGroups()
		{
			if (audioGroups == null)
			{
				audioGroups = new AudioGroup[AudioGroupCount];
			}
			else if (audioGroups.Length != AudioGroupCount)
			{
				Array.Resize(ref audioGroups, AudioGroupCount);
			}
		}

		public AudioGroup GetAudioGroup(AudioGroupEnum audioGroupEnum)
		{
			if (audioGroupEnum < AudioGroupEnum.IDLE || (int)audioGroupEnum >= audioGroups.Length)
			{
				return null;
			}
			return audioGroups[(int)audioGroupEnum];
		}

		public void EnsureAnimationsByType()
		{
			if (animationsByType == null)
			{
				animationsByType = new string[AnimationCount];
			}
			else if (animationsByType.Length != AnimationCount)
			{
				Array.Resize(ref animationsByType, AnimationCount);
			}
		}

		public string GetAnimationName(AnimationEnum animationEnum)
		{
			if (animationEnum < AnimationEnum.HUNGER || (int)animationEnum >= animationsByType.Length)
			{
				return string.Empty;
			}
			return animationsByType[(int)animationEnum];
		}

		public Mesh GetPrimaryMesh()
		{
			if (templateMeshes == null)
			{
				return null;
			}
			for (int i = 0; i < templateMeshes.Count; i++)
			{
				TemplateMesh templateMesh = templateMeshes[i];
				if (templateMesh != null && templateMesh.mesh != null)
				{
					return templateMesh.mesh;
				}
			}
			return null;
		}

		public static int GetMinBlendshapeVertexCountForMesh(Mesh mesh, float epsilon = 1E-06f)
		{
			if (mesh == null || mesh.blendShapeCount <= 0)
			{
				return 0;
			}
			int vertexCount = mesh.vertexCount;
			if (vertexCount <= 0)
			{
				return 0;
			}
			float num = epsilon * epsilon;
			Vector3[] array = new Vector3[vertexCount];
			int num2 = 0;
			for (int i = 0; i < mesh.blendShapeCount; i++)
			{
				int blendShapeFrameCount = mesh.GetBlendShapeFrameCount(i);
				for (int j = 0; j < blendShapeFrameCount; j++)
				{
					mesh.GetBlendShapeFrameVertices(i, j, array, null, null);
					int num3 = -1;
					for (int k = 0; k < array.Length; k++)
					{
						if (array[k].sqrMagnitude > num)
						{
							num3 = k;
						}
					}
					num2 = Mathf.Max(num2, num3 + 1);
				}
			}
			return num2;
		}
	}
}
