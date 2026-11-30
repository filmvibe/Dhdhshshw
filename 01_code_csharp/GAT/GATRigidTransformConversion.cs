using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GAT
{
	public sealed class GATRigidTransformConversion : MonoBehaviour, IWorldSerializationParticipant
	{
		private sealed class ConvertedRigid
		{
			public ConversionSetting setting;

			public byte health;
		}

		private const string WorldSerializationSectionId = "gat.rigid.conversion";

		[SerializeField]
		private ConversionSetting[] conversionSettings = Array.Empty<ConversionSetting>();

		[SerializeField]
		private AudioGroup ropeTieAudioGroup;

		[SerializeField]
		private AudioGroup ropeUntieAudioGroup;

		private readonly Dictionary<RigidTransform, ConvertedRigid> convertedRigids = new Dictionary<RigidTransform, ConvertedRigid>();

		private void OnDestroy()
		{
			convertedRigids.Clear();
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("gat.rigid.conversion", this, 150, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		public bool CanConvert(Handle handle)
		{
			if (World.gat == null || World.rigidTransformManager == null || !World.gat.IsHandleValid(handle))
			{
				return false;
			}
			ConversionSetting conversionSetting = FindSetting(World.gat.GetTemplateFromHandle(handle));
			int index;
			if (conversionSetting != null && conversionSetting.prefab != null)
			{
				return World.rigidTransformManager.TryGetPrefabIndex(conversionSetting.prefab.gameObject, out index);
			}
			return false;
		}

		public bool CanTieUp(Handle handle, RigidTransform bindingRigid)
		{
			if (bindingRigid != null && bindingRigid.SelfMaterial == ConstructionMaterial.GRASS && World.gatSharedCollisionsBerserkBehavior != null && World.gatSharedCollisionsBerserkBehavior.IsKnockedOut(handle))
			{
				return CanConvert(handle);
			}
			return false;
		}

		public bool AttemptTieUp(Handle handle, RigidTransform bindingRigid)
		{
			if (!CanTieUp(handle, bindingRigid) || !AttemptConversion(handle))
			{
				return false;
			}
			World.rigidTransformManager?.Delete(bindingRigid);
			return true;
		}

		public bool CanConvert(RigidTransform rigid)
		{
			if (!TryGetConvertedRigid(rigid, out var converted) || World.gat == null || World.rigidTransformManager == null || converted.setting.template == null)
			{
				return false;
			}
			return World.gat.GetTemplateIndex(converted.setting.template) >= 0;
		}

		public bool AttemptConversion(Handle handle)
		{
			if (!CanConvert(handle) || World.gat == null || !World.gat.TryGetInstanceInfoImmediate(handle, out var info))
			{
				return false;
			}
			return ConvertToRigidTransform(handle, info.health);
		}

		public bool ConvertToRigidTransform(Handle handle, byte health)
		{
			if (!CanConvert(handle) || World.gat == null || World.rigidTransformManager == null)
			{
				return false;
			}
			Template templateFromHandle = World.gat.GetTemplateFromHandle(handle);
			ConversionSetting conversionSetting = FindSetting(templateFromHandle);
			if (conversionSetting == null || conversionSetting.prefab == null)
			{
				return false;
			}
			Matrix4x4? instanceMatrixImmediate = World.gat.GetInstanceMatrixImmediate(handle);
			if (!instanceMatrixImmediate.HasValue)
			{
				return false;
			}
			Matrix4x4 value = instanceMatrixImmediate.Value;
			Vector3 position = value.GetColumn(3);
			position += Vector3.up * conversionSetting.spawnYOffset;
			Quaternion rotation = value.rotation * Quaternion.Euler(0f, 0f, 180f);
			RigidTransform rigidTransform = World.rigidTransformManager.Spawn(conversionSetting.prefab.gameObject, position, rotation);
			if (rigidTransform == null)
			{
				return false;
			}
			rigidTransform.SetFrozen(value: true);
			convertedRigids[rigidTransform] = new ConvertedRigid
			{
				setting = conversionSetting,
				health = (byte)Mathf.Min(15, health)
			};
			World.gatSharedCollisionsBerserkBehavior?.ClearKnockedOut(handle);
			World.gat.DeleteInstance(handle);
			World.soundManager?.PlayAudioGroup(rigidTransform.position, ropeTieAudioGroup);
			return true;
		}

		public bool ConvertToHandle(RigidTransform rigid)
		{
			if (!TryGetConvertedRigid(rigid, out var converted) || World.gat == null || World.rigidTransformManager == null)
			{
				return false;
			}
			if (converted.setting.template == null)
			{
				return false;
			}
			int templateIndex = World.gat.GetTemplateIndex(converted.setting.template);
			if (templateIndex < 0)
			{
				return false;
			}
			Vector3 vector = rigid.transform.TransformPoint(Vector3.up * converted.setting.spawnYOffset / 2f) + Vector3.down * converted.setting.spawnYOffset / 2f;
			Quaternion q = Tools.SafeLookRotation(Tools.FlatForward(rigid.rotation * Vector3.forward), Vector3.up);
			Matrix4x4 matrix4x = Matrix4x4.TRS(vector, q, Vector3.one);
			convertedRigids.Remove(rigid);
			World.gat.CreateInstances(new Matrix4x4[1] { matrix4x }, templateIndex, (Handle[] handles) =>
			{
				World.rigidTransformManager?.Delete(rigid);
				if (handles != null && handles.Length != 0)
				{
					Handle handle = handles[0];
					if (!handle.isNull && World.gat.IsHandleValid(handle))
					{
						Template template = World.gat.GetTemplate(templateIndex);
						if (template != null)
						{
							World.gat.SetInstanceInfo(handle, new GATInstanceInfo(byte.MaxValue, template.faction, Vector2.zero, template.speedIndex, 0, converted.health, 0));
						}
						if (!(World.gatAnimationManager == null))
						{
							GATAnimationManager gatAnimationManager = World.gatAnimationManager;
							Handle[] handles2 = new Handle[1] { handle };
							AnimationEnum playWhenRestored = converted.setting.playWhenRestored;
							Template templateHint = template;
							gatAnimationManager.PlayAnimations(handles2, playWhenRestored, null, filterOnlyWhenIdling: false, null, templateHint);
						}
					}
				}
			});
			World.soundManager?.PlayAudioGroup(vector, ropeUntieAudioGroup);
			return true;
		}

		private ConversionSetting FindSetting(Template template)
		{
			if (template == null || conversionSettings == null)
			{
				return null;
			}
			for (int i = 0; i < conversionSettings.Length; i++)
			{
				ConversionSetting conversionSetting = conversionSettings[i];
				if (conversionSetting != null && conversionSetting.template == template)
				{
					return conversionSetting;
				}
			}
			return null;
		}

		private int FindSettingIndex(ConversionSetting target)
		{
			if (target == null || conversionSettings == null)
			{
				return -1;
			}
			for (int i = 0; i < conversionSettings.Length; i++)
			{
				if (conversionSettings[i] == target)
				{
					return i;
				}
			}
			return -1;
		}

		private bool TryGetConvertedRigid(RigidTransform rigid, out ConvertedRigid converted)
		{
			converted = null;
			CleanupDestroyedRigids();
			if (rigid != null && convertedRigids.TryGetValue(rigid, out converted) && converted != null)
			{
				return converted.setting != null;
			}
			return false;
		}

		private void CleanupDestroyedRigids()
		{
			List<RigidTransform> list = null;
			foreach (KeyValuePair<RigidTransform, ConvertedRigid> convertedRigid in convertedRigids)
			{
				if (!(convertedRigid.Key != null))
				{
					if (list == null)
					{
						list = new List<RigidTransform>();
					}
					list.Add(convertedRigid.Key);
				}
			}
			if (list != null)
			{
				for (int i = 0; i < list.Count; i++)
				{
					convertedRigids.Remove(list[i]);
				}
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			CleanupDestroyedRigids();
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 67, 86, 84);
				List<(int, int, byte)> list = new List<(int, int, byte)>();
				if (World.rigidTransformManager != null)
				{
					foreach (KeyValuePair<RigidTransform, ConvertedRigid> convertedRigid in convertedRigids)
					{
						if (World.rigidTransformManager.TryGetManagedIndex(convertedRigid.Key, out var index))
						{
							int num = FindSettingIndex(convertedRigid.Value.setting);
							if (num >= 0)
							{
								list.Add((index, num, convertedRigid.Value.health));
							}
						}
					}
				}
				binaryWriter.Write(list.Count);
				for (int i = 0; i < list.Count; i++)
				{
					binaryWriter.Write(list[i].Item1);
					binaryWriter.Write(list[i].Item2);
					binaryWriter.Write(list[i].Item3);
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.ReadSerializationMagic(binaryReader, stream, 67, 86, 84, "GAT rigid conversion section");
				int num = binaryReader.ReadInt32();
				if (num < 0 || num > (stream.Length - stream.Position) / 9)
				{
					throw new InvalidDataException("Invalid GAT rigid conversion count.");
				}
				convertedRigids.Clear();
				for (int i = 0; i < num; i++)
				{
					int index = binaryReader.ReadInt32();
					int num2 = binaryReader.ReadInt32();
					byte health = binaryReader.ReadByte();
					if (conversionSettings == null || num2 < 0 || num2 >= conversionSettings.Length || conversionSettings[num2] == null || World.rigidTransformManager == null || !World.rigidTransformManager.TryGetManagedRigid(index, out var rigid))
					{
						throw new InvalidDataException("GAT rigid conversion metadata does not match the loaded world.");
					}
					convertedRigids[rigid] = new ConvertedRigid
					{
						setting = conversionSettings[num2],
						health = health
					};
				}
			}
			yield break;
		}
	}
}
