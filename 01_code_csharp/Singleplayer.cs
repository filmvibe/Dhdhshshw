using System;
using System.Collections;
using System.Collections.Generic;
using GAT;
using UnityEngine;

public class Singleplayer : MonoBehaviour, IRunOvernight
{
	[SerializeField]
	private Template spawnTemplate;

	[SerializeField]
	private Template playerTemplate;

	[SerializeField]
	private int seed = 1;

	[SerializeField]
	private int childCountStart = 1;

	[SerializeField]
	private float childGrowthMult = 0.3f;

	[SerializeField]
	private int radius = 50;

	[SerializeField]
	private NavManager navManager;

	[SerializeField]
	private Heightfield heightfield;

	[SerializeField]
	private ChildGrowthAnimation childGrowthAnimationPrefab;

	[SerializeField]
	private Transform childGrowthUIParent;

	[SerializeField]
	private LightManager lightManager;

	[SerializeField]
	private Texture2D heightfieldTexture;

	[SerializeField]
	private Texture2D effectsTexture;

	private IEnumerator Start()
	{
		while (World.worldSerializer?.isLoadingInProgress ?? false)
		{
			yield return null;
		}
		if (heightfield != null && heightfieldTexture != null)
		{
			heightfield.CopyHeightTexture(heightfieldTexture);
		}
		if (heightfield != null && effectsTexture != null)
		{
			heightfield.CopyEffectsTexture(effectsTexture);
		}
		UnityEngine.Random.InitState(seed);
		StartCoroutine(InitializeChildren());
		OvernightRunner.Run();
	}

	private IEnumerator InitializeChildren()
	{
		if (playerTemplate == null || !TryGetTemplateIndex(playerTemplate, out var templateIndex, "playerTemplate"))
		{
			yield break;
		}
		if (!TryGetRandomWalkableSpawnPosition(out var position))
		{
			Debug.LogWarning("[Singleplayer] Failed to find a walkable player spawn location.");
			position = Vector3.zero;
		}
		Handle playerHandle = Handle.Null;
		bool playerCreated = false;
		World.gat.CreateInstance(Matrix4x4.TRS(position, Quaternion.identity, Vector3.one), templateIndex, (Handle createdHandle) =>
		{
			playerHandle = createdHandle;
			playerCreated = true;
		});
		while (!playerCreated)
		{
			yield return null;
		}
		if (playerHandle.isNull)
		{
			Debug.LogWarning("[Singleplayer] Failed to create the player instance.");
			yield break;
		}
		World.playerController?.gameObject.SetActive(value: true);
		World.playerController?.Possess(playerHandle);
		if (TryGetSpawnTemplateIndex(out var templateIndex2))
		{
			SpawnChildren(Mathf.Max(0, childCountStart), templateIndex2);
			yield return null;
		}
	}

	public void GrowChildren(Action onComplete)
	{
		StartCoroutine(GrowChildrenRoutine(onComplete));
	}

	private IEnumerator GrowChildrenRoutine(Action onComplete)
	{
		if (!TryGetSpawnTemplateIndex(out var templateIndex))
		{
			onComplete?.Invoke();
			yield break;
		}
		int currentChildCount = GetCurrentChildCount();
		int growthCount = Mathf.CeilToInt((float)currentChildCount * Mathf.Max(1f, childGrowthMult));
		if (childGrowthAnimationPrefab != null)
		{
			bool animationFinished = false;
			UnityEngine.Object.Instantiate(childGrowthAnimationPrefab, childGrowthUIParent, worldPositionStays: false).AnimateChildCounter(growthCount, () =>
			{
				animationFinished = true;
			});
			while (!animationFinished)
			{
				yield return null;
			}
		}
		SpawnChildren(growthCount, templateIndex);
		onComplete?.Invoke();
	}

	public void RunOvernight()
	{
		World.gatHungerBehavior.SetHungerType((World.dayManager.Day % 3 == 2) ? HungerType.THIRST : HungerType.FOOD);
		World.gatHungerBehavior.IncreaseHunger();
	}

	private bool TryGetSpawnTemplateIndex(out int templateIndex)
	{
		return TryGetTemplateIndex(spawnTemplate, out templateIndex, "spawnTemplate");
	}

	private bool TryGetTemplateIndex(Template template, out int templateIndex, string templateLabel)
	{
		templateIndex = ((!(template == null)) ? ((World.gat != null) ? World.gat.GetTemplateIndex(template) : (-1)) : 0);
		IReadOnlyList<GATTemplateEntry> readOnlyList = World.gat?.GetTemplateEntries();
		if (World.gat == null || readOnlyList == null || templateIndex < 0 || templateIndex >= readOnlyList.Count)
		{
			Debug.LogWarning("[Singleplayer] " + templateLabel + " is not configured.");
			return false;
		}
		return true;
	}

	public int GetCurrentChildCount()
	{
		if (!TryGetSpawnTemplateIndex(out var templateIndex))
		{
			return 0;
		}
		return GetCurrentChildCount(templateIndex);
	}

	private int GetCurrentChildCount(int templateIndex)
	{
		IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
		if (templateEntries == null || templateIndex < 0 || templateIndex >= templateEntries.Count || templateEntries[templateIndex] == null)
		{
			return 0;
		}
		return templateEntries[templateIndex].count;
	}

	private int SpawnChildren(int childCount, int templateIndex)
	{
		if (childCount <= 0)
		{
			return 0;
		}
		List<Matrix4x4> list = new List<Matrix4x4>(childCount);
		int num = Mathf.Max(childCount * 32, 64);
		int num2 = 0;
		while (list.Count < childCount && num2 < num)
		{
			num2++;
			if (TryGetRandomWalkableSpawnPosition(out var position))
			{
				list.Add(Matrix4x4.TRS(position, Quaternion.identity, Vector3.one));
			}
		}
		if (list.Count == 0)
		{
			Debug.LogWarning("[Singleplayer] Failed to find any walkable child spawn locations.");
			return 0;
		}
		if (list.Count < childCount)
		{
			Debug.LogWarning($"[Singleplayer] Only found {list.Count}/{childCount} walkable child spawn locations within {num} attempts.");
		}
		World.gat?.CreateInstances(list.ToArray(), templateIndex);
		return list.Count;
	}

	private IEnumerator AnimateLights(List<int> ids, List<Vector3> bases, List<Color> colors)
	{
		int n = ids.Count;
		float[] yPhases = new float[n];
		float[] ySpeeds = new float[n];
		float[] orbitPhases = new float[n];
		float[] orbitSpeeds = new float[n];
		float[] orbitRadii = new float[n];
		for (int i = 0; i < n; i++)
		{
			yPhases[i] = UnityEngine.Random.value * MathF.PI * 2f;
			ySpeeds[i] = UnityEngine.Random.Range(0.5f, 1.5f);
			orbitPhases[i] = UnityEngine.Random.value * MathF.PI * 2f;
			orbitSpeeds[i] = UnityEngine.Random.Range(0.3f, 1f);
			orbitRadii[i] = UnityEngine.Random.Range(1f, 3f);
		}
		while (true)
		{
			float time = Time.time;
			for (int j = 0; j < n; j++)
			{
				float y = Mathf.Sin(time * ySpeeds[j] + yPhases[j]) + 1.5f;
				float f = time * orbitSpeeds[j] + orbitPhases[j];
				float num = orbitRadii[j];
				Vector3 vector = bases[j] + new Vector3(Mathf.Cos(f) * num, y, Mathf.Sin(f) * num);
				Debug.DrawLine(vector, vector + Vector3.up * 0.5f, colors[j]);
				lightManager.UpdateLight(ids[j], vector, colors[j]);
			}
			yield return null;
		}
	}

	private bool TryGetRandomWalkableSpawnPosition(out Vector3 position)
	{
		if (navManager == null)
		{
			position = Vector3.zero;
			return false;
		}
		Vector3 obj = ((Camera.main != null) ? Camera.main.transform.position : Vector3.zero);
		int num = Mathf.FloorToInt(obj.x);
		int num2 = Mathf.FloorToInt(obj.z);
		int num3 = num + UnityEngine.Random.Range(-radius, radius);
		int num4 = num2 + UnityEngine.Random.Range(-radius, radius);
		int num5 = 0;
		if (heightfield != null)
		{
			num5 = Mathf.Clamp(Mathf.FloorToInt(heightfield.GetWorldHeightAtQuadCenter(num3, num4)), 0, 255);
		}
		for (int num6 = num5; num6 >= 0; num6--)
		{
			Vector3Int cell = new Vector3Int(num3, num6, num4);
			if (navManager.IsWalkableSurface(cell))
			{
				position = new Vector3((float)cell.x + 0.5f, cell.y, (float)cell.z + 0.5f);
				return true;
			}
		}
		position = Vector3.zero;
		return false;
	}
}
