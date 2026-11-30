using System.Collections.Generic;
using UnityEngine;

[AddComponentMenu("Dynamic Bone/Dynamic Bone Manager")]
[DefaultExecutionOrder(1000)]
public class DynamicBoneManager : MonoBehaviour
{
	[Tooltip("Global dynamic bone simulation rate.")]
	public float m_UpdateRate = 60f;

	private static DynamicBoneManager s_Instance;

	private readonly List<DynamicBone> m_DynamicBones = new List<DynamicBone>();

	private float m_Time;

	private int m_PrepareFrame;

	private bool m_HasPreUpdate;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	private static void ResetStatics()
	{
		s_Instance = null;
	}

	internal static void Register(DynamicBone dynamicBone)
	{
		DynamicBoneManager orCreate = GetOrCreate();
		if (!orCreate.m_DynamicBones.Contains(dynamicBone))
		{
			int num = orCreate.m_DynamicBones.Count;
			while (num > 0 && CompareQueueOrder(orCreate.m_DynamicBones[num - 1], dynamicBone) > 0)
			{
				num--;
			}
			orCreate.m_DynamicBones.Insert(num, dynamicBone);
		}
	}

	internal static void Unregister(DynamicBone dynamicBone)
	{
		if (s_Instance != null)
		{
			s_Instance.m_DynamicBones.Remove(dynamicBone);
		}
	}

	private void Awake()
	{
		if (s_Instance != null && s_Instance != this)
		{
			Object.Destroy(base.gameObject);
		}
		else
		{
			s_Instance = this;
		}
	}

	private void OnDestroy()
	{
		if (s_Instance == this)
		{
			s_Instance = null;
		}
	}

	private void OnValidate()
	{
		m_UpdateRate = Mathf.Max(m_UpdateRate, 0f);
	}

	private void Update()
	{
		int count = m_DynamicBones.Count;
		while (count-- > 0)
		{
			DynamicBone dynamicBone = m_DynamicBones[count];
			if (dynamicBone != null && dynamicBone.enabled)
			{
				dynamicBone.PreUpdate();
			}
		}
		m_HasPreUpdate = m_DynamicBones.Count > 0;
	}

	private void LateUpdate()
	{
		if (!m_HasPreUpdate)
		{
			return;
		}
		m_HasPreUpdate = false;
		m_PrepareFrame++;
		GetUpdateStep(out var loop, out var timeVar);
		for (int i = 0; i < m_DynamicBones.Count; i++)
		{
			DynamicBone dynamicBone = m_DynamicBones[i];
			if (dynamicBone == null || !dynamicBone.enabled)
			{
				continue;
			}
			dynamicBone.SetWeight(dynamicBone.m_BlendWeight);
			dynamicBone.CheckDistance();
			if (dynamicBone.IsNeedUpdate())
			{
				dynamicBone.Prepare(m_PrepareFrame);
				if (loop > 0)
				{
					dynamicBone.UpdateParticles(timeVar, loop);
				}
				else
				{
					dynamicBone.SkipUpdateParticles();
				}
				dynamicBone.ApplyParticlesToTransforms();
			}
		}
	}

	private void GetUpdateStep(out int loop, out float timeVar)
	{
		loop = 1;
		timeVar = 1f;
		if (m_UpdateRate <= 0f)
		{
			return;
		}
		float num = 1f / m_UpdateRate;
		m_Time += Time.deltaTime;
		loop = 0;
		while (m_Time >= num)
		{
			m_Time -= num;
			if (++loop >= 3)
			{
				m_Time = 0f;
				break;
			}
		}
	}

	private static int CompareQueueOrder(DynamicBone first, DynamicBone second)
	{
		int num = ((first.m_QueueIndex < 0) ? int.MaxValue : first.m_QueueIndex);
		int value = ((second.m_QueueIndex < 0) ? int.MaxValue : second.m_QueueIndex);
		return num.CompareTo(value);
	}

	private static DynamicBoneManager GetOrCreate()
	{
		if (s_Instance != null)
		{
			return s_Instance;
		}
		s_Instance = Object.FindFirstObjectByType<DynamicBoneManager>();
		if (s_Instance == null)
		{
			s_Instance = new GameObject("DynamicBoneManager").AddComponent<DynamicBoneManager>();
		}
		return s_Instance;
	}
}
