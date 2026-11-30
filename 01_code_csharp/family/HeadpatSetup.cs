using System;
using System.Collections.Generic;
using GAT;
using UnityEngine;

namespace family
{
	public sealed class HeadpatSetup : MonoBehaviour
	{
		[Serializable]
		public sealed class EarBone
		{
			[SerializeField]
			public Transform transform;

			[SerializeField]
			public float degreeCenter;

			[SerializeField]
			public float degreeRange;

			[SerializeField]
			public float multiplier = 1f;

			[SerializeField]
			public bool eyeSide;

			[SerializeField]
			public string eyeBlinkBlendshape = string.Empty;
		}

		private struct RootProxyPair
		{
			public Transform original;

			public Transform proxy;
		}

		private static readonly Vector3[] SphereDirections = new Vector3[3]
		{
			Vector3.right,
			Vector3.up,
			Vector3.forward
		};

		[SerializeField]
		private Transform[] addDynamicBoneRootProxies;

		[SerializeField]
		private MeshRenderer m_headpatSphere;

		[SerializeField]
		private Transform m_headBone;

		[SerializeField]
		private EarBone[] m_earBones;

		[SerializeField]
		private SpringBoneSettings headSettings = new SpringBoneSettings();

		[SerializeField]
		private SpringBoneSettings earSettings = new SpringBoneSettings();

		[SerializeField]
		private AudioSource m_scratchLoop;

		[SerializeField]
		private CharacterVoice m_mouth;

		[SerializeField]
		private AudioVoiceLine[] activeHeadpatSounds = Array.Empty<AudioVoiceLine>();

		[SerializeField]
		private AudioVoiceLine[] activeChinpatSounds = Array.Empty<AudioVoiceLine>();

		[SerializeField]
		private float minNextSoundInterval = 2f;

		[SerializeField]
		private float maxNextSoundInterval = 5f;

		private bool initialized;

		private readonly List<RootProxyPair> rootProxyPairs = new List<RootProxyPair>();

		public MeshRenderer headpatSphere => m_headpatSphere;

		public Transform headBone => m_headBone;

		public EarBone[] earBones => m_earBones;

		public SpringBoneSettings HeadSettings => headSettings;

		public SpringBoneSettings EarSettings => earSettings;

		public AudioSource scratchLoop => m_scratchLoop;

		public CharacterVoice mouth => m_mouth;

		public AudioVoiceLine[] ActiveHeadpatSounds => activeHeadpatSounds;

		public AudioVoiceLine[] ActiveChinpatSounds => activeChinpatSounds;

		public float MinNextSoundInterval => minNextSoundInterval;

		public float MaxNextSoundInterval => maxNextSoundInterval;

		private Camera GizmoCamera => Camera.main;

		private void OnEnable()
		{
			if (initialized || addDynamicBoneRootProxies == null || addDynamicBoneRootProxies.Length == 0)
			{
				return;
			}
			initialized = true;
			DynamicBone[] componentsInChildren = GetComponentsInChildren<DynamicBone>(includeInactive: true);
			Dictionary<Transform, Transform> dictionary = new Dictionary<Transform, Transform>();
			for (int i = 0; i < addDynamicBoneRootProxies.Length; i++)
			{
				Transform transform = addDynamicBoneRootProxies[i];
				if (!(transform == null))
				{
					if (!dictionary.TryGetValue(transform, out var value))
					{
						value = CreateProxyRoot(transform);
						dictionary.Add(transform, value);
						rootProxyPairs.Add(new RootProxyPair
						{
							original = transform,
							proxy = value
						});
					}
					for (int j = 0; j < componentsInChildren.Length; j++)
					{
						ReplaceExclusion(componentsInChildren[j], transform, value);
					}
				}
			}
		}

		public Transform GetRuntimeEarBoneTransform(EarBone earBone)
		{
			if (earBone?.transform == null)
			{
				return null;
			}
			for (int i = 0; i < rootProxyPairs.Count; i++)
			{
				RootProxyPair rootProxyPair = rootProxyPairs[i];
				if (rootProxyPair.original == earBone.transform)
				{
					return rootProxyPair.proxy;
				}
			}
			return null;
		}

		private void OnDrawGizmos()
		{
			Camera gizmoCamera = GizmoCamera;
			if (m_headpatSphere == null || gizmoCamera == null || m_earBones == null)
			{
				return;
			}
			Vector3 centerScreenPoint = gizmoCamera.WorldToScreenPoint(m_headpatSphere.transform.position);
			float sphereScreenRadius = GetSphereScreenRadius(gizmoCamera, m_headpatSphere);
			if (centerScreenPoint.z < 0f || sphereScreenRadius <= 0f)
			{
				return;
			}
			Color color = Gizmos.color;
			for (int i = 0; i < m_earBones.Length; i++)
			{
				EarBone earBone = m_earBones[i];
				if (earBone != null)
				{
					Gizmos.color = Color.cyan;
					Gizmos.DrawLine(m_headpatSphere.transform.position, GetGizmoRangePoint(gizmoCamera, centerScreenPoint, sphereScreenRadius, earBone.degreeCenter - Mathf.Abs(earBone.degreeRange)));
					Gizmos.color = Color.magenta;
					Gizmos.DrawLine(m_headpatSphere.transform.position, GetGizmoRangePoint(gizmoCamera, centerScreenPoint, sphereScreenRadius, earBone.degreeCenter + Mathf.Abs(earBone.degreeRange)));
				}
			}
			Gizmos.color = color;
		}

		private static Vector3 GetGizmoRangePoint(Camera activeCamera, Vector3 centerScreenPoint, float screenRadius, float angle)
		{
			Vector2 vector = new Vector2(Mathf.Cos(angle * (MathF.PI / 180f)), Mathf.Sin(angle * (MathF.PI / 180f)));
			Vector3 vector2 = centerScreenPoint + (Vector3)(vector * screenRadius);
			return activeCamera.ScreenToWorldPoint(new Vector3(vector2.x, vector2.y, centerScreenPoint.z));
		}

		private static float GetSphereScreenRadius(Camera activeCamera, MeshRenderer headpatSphere)
		{
			Bounds localBounds = headpatSphere.localBounds;
			Vector3 center = localBounds.center;
			float num = Mathf.Max(localBounds.extents.x, Mathf.Max(localBounds.extents.y, localBounds.extents.z));
			Transform transform = headpatSphere.transform;
			Vector3 vector = activeCamera.WorldToScreenPoint(transform.TransformPoint(center));
			if (vector.z < 0f || num <= 1E-06f)
			{
				return 0f;
			}
			float num2 = 0f;
			for (int i = 0; i < SphereDirections.Length; i++)
			{
				Vector3 position = transform.TransformPoint(center + SphereDirections[i] * num);
				Vector3 vector2 = activeCamera.WorldToScreenPoint(position);
				num2 = Mathf.Max(num2, Vector2.Distance(vector, vector2));
			}
			return num2;
		}

		private void LateUpdate()
		{
			for (int i = 0; i < rootProxyPairs.Count; i++)
			{
				RootProxyPair rootProxyPair = rootProxyPairs[i];
				if (!(rootProxyPair.original == null) && !(rootProxyPair.proxy == null))
				{
					rootProxyPair.proxy.SetLocalPositionAndRotation(rootProxyPair.original.localPosition, rootProxyPair.original.localRotation);
					rootProxyPair.original.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
				}
			}
		}

		private static Transform CreateProxyRoot(Transform originalRoot)
		{
			Transform transform = new GameObject(originalRoot.name + " Headpat Root Proxy").transform;
			transform.SetParent(originalRoot.parent, worldPositionStays: false);
			transform.localPosition = originalRoot.localPosition;
			transform.localRotation = originalRoot.localRotation;
			transform.localScale = originalRoot.localScale;
			originalRoot.SetParent(transform, worldPositionStays: true);
			return transform;
		}

		private static void ReplaceExclusion(DynamicBone dynamicBone, Transform originalRoot, Transform proxyRoot)
		{
			if (dynamicBone == null || dynamicBone.m_Exclusions == null)
			{
				return;
			}
			for (int i = 0; i < dynamicBone.m_Exclusions.Count; i++)
			{
				if (dynamicBone.m_Exclusions[i] == originalRoot)
				{
					dynamicBone.m_Exclusions[i] = proxyRoot;
				}
			}
		}
	}
}
