using System.Collections.Generic;
using GAT;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

namespace family
{
	[DisallowMultipleComponent]
	public sealed class CloudManager : MonoBehaviour
	{
		private const string GenerateCloudsKernelName = "GenerateClouds";

		private const int ThreadsPerGroup = 8;

		private const int BC4BlockSize = 4;

		private const int BC4BytesPerBlock = 8;

		[Header("Cloud Resources")]
		[Range(1f, 1024f)]
		[SerializeField]
		private int cloudTextureResolution = 512;

		[Range(1f, 1024f)]
		[SerializeField]
		private int cloudMeshResolution = 512;

		[SerializeField]
		private ComputeShader cloudComputeShader;

		[FormerlySerializedAs("cloudMaterial")]
		[SerializeField]
		private Material material;

		[Header("Cloud Shape")]
		[Min(0.001f)]
		[SerializeField]
		private float cloudHeight = 100f;

		[Min(0.001f)]
		[SerializeField]
		private float cloudScale = 1000f;

		[Header("Perlin Noise")]
		[Range(1f, 32f)]
		[SerializeField]
		private float perlinNoiseScale = 4f;

		[Range(0.25f, 4f)]
		[SerializeField]
		private float perlinNoisePow = 1f;

		private Texture2D cloudTexture;

		private MaterialPropertyBlock cloudProperties;

		private readonly List<ComputeBuffer> pendingCloudBlockBuffers = new List<ComputeBuffer>();

		private int generateCloudsKernel = -1;

		private int cloudGeneration;

		private uint cloudSeed;

		public static CloudManager ActiveInstance { get; private set; }

		public float CloudHeight => cloudHeight;

		public void SetCloudTriCullEnabled(bool enabled)
		{
			if (material != null)
			{
				material.SetFloat(Constants.enableCloudTriCullID, enabled ? 1f : 0f);
			}
		}

		private void Awake()
		{
			GenerateClouds();
		}

		private void OnEnable()
		{
			if (ActiveInstance != null && ActiveInstance != this)
			{
				Debug.LogError("[CloudManager] Only one active CloudManager instance is supported.", this);
				base.enabled = false;
				return;
			}
			ActiveInstance = this;
			if (cloudTexture == null)
			{
				GenerateClouds();
			}
		}

		private void OnDisable()
		{
			if (ActiveInstance == this)
			{
				ActiveInstance = null;
			}
			ReleaseResources();
		}

		public void GenerateClouds()
		{
			if (cloudComputeShader == null)
			{
				Debug.LogError("CloudManager requires a cloud compute shader.", this);
				return;
			}
			CreateCloudTexture(GetTextureResolution());
			if (cloudTexture == null)
			{
				Debug.LogError("CloudManager could not create its BC4 cloud texture.", this);
				return;
			}
			if (generateCloudsKernel < 0)
			{
				generateCloudsKernel = cloudComputeShader.FindKernel("GenerateClouds");
			}
			int num = Mathf.CeilToInt((float)cloudTexture.width / 4f);
			int blockCount = num * num;
			ComputeBuffer cloudBlocks = new ComputeBuffer(blockCount, 8, ComputeBufferType.Structured);
			pendingCloudBlockBuffers.Add(cloudBlocks);
			cloudSeed = (uint)Random.Range(1, int.MaxValue);
			cloudComputeShader.SetInt(Constants.cloudTextureResolutionID, cloudTexture.width);
			cloudComputeShader.SetFloat(Constants.perlinNoiseScaleID, perlinNoiseScale);
			cloudComputeShader.SetFloat(Constants.perlinNoisePowID, perlinNoisePow);
			cloudComputeShader.SetInt(Constants.cloudSeedID, (int)cloudSeed);
			cloudComputeShader.SetBuffer(generateCloudsKernel, Constants.cloudBlocksID, cloudBlocks);
			int num2 = Mathf.CeilToInt((float)num / 8f);
			cloudComputeShader.Dispatch(generateCloudsKernel, num2, num2, 1);
			int generation = ++cloudGeneration;
			AsyncGPUReadback.Request(cloudBlocks, (AsyncGPUReadbackRequest request) =>
			{
				OnCloudBlocksReadback(request, cloudBlocks, generation, blockCount);
			});
		}

		public void RenderForCamera(UnsafeCommandBuffer cmd, Camera camera)
		{
			if (cmd == null || camera == null || !base.isActiveAndEnabled)
			{
				return;
			}
			EnsureResources();
			if (!(material == null) && !(cloudTexture == null))
			{
				ApplyCloudTexture();
				int num = Mathf.Max(1, cloudMeshResolution);
				float value = Mathf.Max(0.001f, cloudScale);
				Vector3 position = camera.transform.position;
				position.y = cloudHeight;
				Vector3 forward = camera.transform.forward;
				int value2 = 0;
				if (Mathf.Abs(forward.x) > Mathf.Abs(forward.z))
				{
					value2 = ((forward.x > 0f) ? 1 : 3);
				}
				else if (forward.z < 0f)
				{
					value2 = 2;
				}
				if (cloudProperties == null)
				{
					cloudProperties = new MaterialPropertyBlock();
				}
				cloudProperties.Clear();
				cloudProperties.SetVector(Constants.cloudOriginID, position);
				cloudProperties.SetInt(Constants.cloudRotationID, value2);
				cloudProperties.SetFloat(Constants.cloudScaleID, value);
				cloudProperties.SetFloat(Constants.cloudMeshResolutionID, num);
				cloudProperties.SetFloat(Constants.cloudDensityID, SkyManager.currentCloudDensity);
				cloudProperties.SetFloat(Constants.cloudVolumetricID, SkyManager.currentCloudVolumetric);
				cloudProperties.SetColor(Constants.cloudColor1ID, SkyManager.currentCloudColor1);
				cloudProperties.SetColor(Constants.cloudColor2ID, SkyManager.currentCloudColor2);
				WeatherManager activeInstance = WeatherManager.ActiveInstance;
				if (activeInstance != null && activeInstance.IsLightningActive)
				{
					Vector3 lightningWorldPosition = activeInstance.LightningWorldPosition;
					cloudProperties.SetVector(Constants.lightningWorldPosID, new Vector4(lightningWorldPosition.x, lightningWorldPosition.z, 0f, 0f));
					cloudProperties.SetFloat(Constants.lightningID, activeInstance.LightningIntensity);
					cloudProperties.SetFloat(Constants.lightningSizeID, activeInstance.LightningSize);
				}
				else
				{
					cloudProperties.SetVector(Constants.lightningWorldPosID, Vector4.zero);
					cloudProperties.SetFloat(Constants.lightningID, 0f);
					cloudProperties.SetFloat(Constants.lightningSizeID, 1f);
				}
				int vertexCount = num * num * 6;
				cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, vertexCount, 1, cloudProperties);
			}
		}

		private void EnsureResources()
		{
			int textureResolution = GetTextureResolution();
			if (cloudTexture == null || cloudTexture.width != textureResolution)
			{
				CreateCloudTexture(textureResolution);
			}
		}

		private int GetTextureResolution()
		{
			return Mathf.CeilToInt((float)Mathf.Max(4, cloudTextureResolution) / 4f) * 4;
		}

		private void CreateCloudTexture(int resolution)
		{
			ReleaseCloudTexture();
			if (TextureFormatSupport.IsSupported("CloudManager", "BC4 cloud texture", GraphicsFormat.R_BC4_UNorm, GraphicsFormatUsage.Sample, this))
			{
				cloudTexture = new Texture2D(resolution, resolution, GraphicsFormat.R_BC4_UNorm, TextureCreationFlags.None)
				{
					name = "CloudManager_BC4",
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Repeat
				};
				generateCloudsKernel = -1;
			}
		}

		private void ApplyCloudTexture()
		{
			if (!(material == null) && !(cloudTexture == null))
			{
				material.SetTexture(Constants.cloudTextureID, cloudTexture);
			}
		}

		private void ReleaseResources()
		{
			ReleaseCloudTexture();
			generateCloudsKernel = -1;
		}

		private void ReleaseCloudTexture()
		{
			cloudGeneration++;
			if (!(cloudTexture == null))
			{
				DestroyCloudObject(cloudTexture);
				cloudTexture = null;
			}
		}

		private void OnCloudBlocksReadback(AsyncGPUReadbackRequest request, ComputeBuffer cloudBlocks, int generation, int blockCount)
		{
			pendingCloudBlockBuffers.Remove(cloudBlocks);
			if (request.hasError)
			{
				Debug.LogError("CloudManager failed to read back BC4 cloud blocks.", this);
			}
			else if (generation == cloudGeneration && cloudTexture != null)
			{
				NativeArray<uint> data = request.GetData<uint>();
				int num = blockCount * 2;
				if (data.Length < num)
				{
					Debug.LogError("CloudManager received an incomplete BC4 cloud texture.", this);
				}
				else
				{
					byte[] array = new byte[blockCount * 8];
					for (int i = 0; i < num; i++)
					{
						uint num2 = data[i];
						int num3 = i * 4;
						array[num3] = (byte)(num2 & 0xFF);
						array[num3 + 1] = (byte)((num2 >> 8) & 0xFF);
						array[num3 + 2] = (byte)((num2 >> 16) & 0xFF);
						array[num3 + 3] = (byte)((num2 >> 24) & 0xFF);
					}
					cloudTexture.LoadRawTextureData(array);
					cloudTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
					ApplyCloudTexture();
				}
			}
			cloudBlocks.Release();
		}

		private static void DestroyCloudObject(Object target)
		{
			if (Application.isPlaying)
			{
				Object.Destroy(target);
			}
			else
			{
				Object.DestroyImmediate(target);
			}
		}
	}
}
