using UnityEngine;
using UnityEngine.VFX;

public class VFXBurstSpawner : MonoBehaviour
{
	[SerializeField]
	private VisualEffect visualEffect;

	private VFXEventAttribute spawnAttribute;

	private void Start()
	{
		spawnAttribute = visualEffect.CreateVFXEventAttribute();
	}

	public void SpawnAtPos(Vector3 position)
	{
		if (spawnAttribute != null)
		{
			spawnAttribute.SetVector3(Constants.VFXpositionID, position);
			visualEffect.SendEvent(Constants.VFXonSpawnID, spawnAttribute);
		}
	}
}
