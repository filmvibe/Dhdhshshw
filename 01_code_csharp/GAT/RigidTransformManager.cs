using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GAT
{
	public class RigidTransformManager : MonoBehaviour, IWorldSerializationParticipant
	{
		private sealed class ManagedRigid
		{
			public int prefabIndex;

			public GameObject instance;

			public RigidTransform rigid;
		}

		private struct RigidSnapshot
		{
			public int prefabIndex;

			public Vector3 position;

			public Quaternion rotation;

			public Vector3 velocity;

			public bool frozen;

			public bool carried;
		}

		private const string WorldSerializationSectionId = "rigid.transforms";

		[SerializeField]
		private List<GameObject> prefabs = new List<GameObject>();

		private readonly List<ManagedRigid> managedRigids = new List<ManagedRigid>();

		public int Count => managedRigids.Count;

		public int PrefabCount
		{
			get
			{
				if (prefabs == null)
				{
					return 0;
				}
				return prefabs.Count;
			}
		}

		public bool TryGetPrefabIndex(GameObject prefab, out int index)
		{
			index = -1;
			if (prefab == null || prefabs == null)
			{
				return false;
			}
			for (int i = 0; i < prefabs.Count; i++)
			{
				if (!(prefabs[i] != prefab))
				{
					index = i;
					return true;
				}
			}
			return false;
		}

		public bool TryGetPrefab(int index, out GameObject prefab)
		{
			prefab = null;
			if (prefabs == null || index < 0 || index >= prefabs.Count)
			{
				return false;
			}
			prefab = prefabs[index];
			return prefab != null;
		}

		public bool TryGetManagedIndex(RigidTransform rigid, out int index)
		{
			index = -1;
			if (rigid == null)
			{
				return false;
			}
			RemoveDestroyedEntries();
			for (int i = 0; i < managedRigids.Count; i++)
			{
				if (!(managedRigids[i].rigid != rigid))
				{
					index = i;
					return true;
				}
			}
			return false;
		}

		public bool TryGetManagedRigid(int index, out RigidTransform rigid)
		{
			int prefabIndex;
			return TryGetManagedRigid(index, out rigid, out prefabIndex);
		}

		public bool TryGetManagedRigid(int index, out RigidTransform rigid, out int prefabIndex)
		{
			rigid = null;
			prefabIndex = -1;
			if (index < 0 || index >= managedRigids.Count)
			{
				return false;
			}
			rigid = managedRigids[index].rigid;
			prefabIndex = managedRigids[index].prefabIndex;
			return rigid != null;
		}

		public RigidTransform Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
		{
			if (!TryGetPrefabIndex(prefab, out var index))
			{
				Debug.LogWarning("[RigidTransformManager] Spawn rejected because the prefab is not registered.");
				return null;
			}
			GameObject gameObject = UnityEngine.Object.Instantiate(prefab, position, rotation, base.transform);
			RigidTransform component = gameObject.GetComponent<RigidTransform>();
			if (component == null)
			{
				UnityEngine.Object.Destroy(gameObject);
				Debug.LogWarning("[RigidTransformManager] Registered prefab '" + prefab.name + "' has no root RigidTransform.");
				return null;
			}
			managedRigids.Add(new ManagedRigid
			{
				prefabIndex = index,
				instance = gameObject,
				rigid = component
			});
			return component;
		}

		public bool TryReplace(RigidTransform source, GameObject prefab, Func<RigidTransform, bool> bindReplacement, out RigidTransform replacement)
		{
			replacement = null;
			if (source == null || prefab == null || bindReplacement == null || !TryGetManagedIndex(source, out var _))
			{
				return false;
			}
			replacement = Spawn(prefab, source.position, source.rotation);
			if (replacement == null)
			{
				return false;
			}
			replacement.RestoreRuntimeState(source.position, source.rotation, source.LinearVelocity, source.IsFrozen, source.IsCarried);
			if (!bindReplacement(replacement))
			{
				Delete(replacement);
				replacement = null;
				return false;
			}
			Delete(source);
			return true;
		}

		public void Delete(RigidTransform rigid)
		{
			if (rigid == null)
			{
				return;
			}
			for (int num = managedRigids.Count - 1; num >= 0; num--)
			{
				if (!(managedRigids[num].rigid != rigid))
				{
					GameObject instance = managedRigids[num].instance;
					managedRigids.RemoveAt(num);
					if (instance != null)
					{
						UnityEngine.Object.Destroy(instance);
					}
					break;
				}
			}
		}

		private void RemoveDestroyedEntries()
		{
			for (int num = managedRigids.Count - 1; num >= 0; num--)
			{
				if (!(managedRigids[num].instance != null) || !(managedRigids[num].rigid != null))
				{
					managedRigids.RemoveAt(num);
				}
			}
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("rigid.transforms", this, 140, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			RemoveDestroyedEntries();
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 82, 73, 71);
				binaryWriter.Write(PrefabCount);
				binaryWriter.Write(managedRigids.Count);
				for (int i = 0; i < managedRigids.Count; i++)
				{
					ManagedRigid managedRigid = managedRigids[i];
					if (managedRigid.rigid == null || !TryGetPrefab(managedRigid.prefabIndex, out var _))
					{
						throw new InvalidDataException("A managed rigid has an invalid prefab entry.");
					}
					binaryWriter.Write(managedRigid.prefabIndex);
					Tools.WriteVector3(binaryWriter, managedRigid.rigid.position);
					Tools.WriteQuaternion(binaryWriter, managedRigid.rigid.rotation);
					Tools.WriteVector3(binaryWriter, managedRigid.rigid.LinearVelocity);
					binaryWriter.Write(managedRigid.rigid.IsFrozen);
					binaryWriter.Write(managedRigid.rigid.IsCarried);
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			RigidSnapshot[] snapshots = ReadWorldSnapshot(stream);
			ClearManagedRigids();
			yield return null;
			for (int i = 0; i < snapshots.Length; i++)
			{
				RigidSnapshot rigidSnapshot = snapshots[i];
				if (!TryGetPrefab(rigidSnapshot.prefabIndex, out var prefab))
				{
					throw new InvalidDataException($"Rigid prefab index {rigidSnapshot.prefabIndex} is not registered.");
				}
				GameObject gameObject = UnityEngine.Object.Instantiate(prefab, rigidSnapshot.position, rigidSnapshot.rotation, base.transform);
				RigidTransform component = gameObject.GetComponent<RigidTransform>();
				if (component == null)
				{
					UnityEngine.Object.Destroy(gameObject);
					throw new InvalidDataException("Registered rigid prefab '" + prefab.name + "' has no root RigidTransform.");
				}
				managedRigids.Add(new ManagedRigid
				{
					prefabIndex = rigidSnapshot.prefabIndex,
					instance = gameObject,
					rigid = component
				});
				component.RestoreRuntimeState(rigidSnapshot.position, rigidSnapshot.rotation, rigidSnapshot.velocity, rigidSnapshot.frozen, rigidSnapshot.carried);
			}
			yield return null;
		}

		private RigidSnapshot[] ReadWorldSnapshot(Stream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			Tools.ReadSerializationMagic(binaryReader, stream, 82, 73, 71, "rigid-transform section");
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			if (num < 0 || num2 < 0 || num != PrefabCount)
			{
				throw new InvalidDataException("Rigid prefab list does not match the saved world.");
			}
			if (num2 > (stream.Length - stream.Position) / 46)
			{
				throw new InvalidDataException("Invalid rigid-transform count.");
			}
			RigidSnapshot[] array = new RigidSnapshot[num2];
			for (int i = 0; i < num2; i++)
			{
				int num3 = binaryReader.ReadInt32();
				if (!TryGetPrefab(num3, out var _))
				{
					throw new InvalidDataException($"Rigid prefab index {num3} is not registered.");
				}
				array[i] = new RigidSnapshot
				{
					prefabIndex = num3,
					position = Tools.ReadVector3(binaryReader),
					rotation = Tools.ReadQuaternion(binaryReader),
					velocity = Tools.ReadVector3(binaryReader),
					frozen = binaryReader.ReadBoolean(),
					carried = binaryReader.ReadBoolean()
				};
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("Rigid-transform section contains trailing data.");
			}
			return array;
		}

		private void ClearManagedRigids()
		{
			for (int num = managedRigids.Count - 1; num >= 0; num--)
			{
				if (managedRigids[num].instance != null)
				{
					UnityEngine.Object.Destroy(managedRigids[num].instance);
				}
			}
			managedRigids.Clear();
		}

		private void OnDestroy()
		{
			ClearManagedRigids();
		}
	}
}
