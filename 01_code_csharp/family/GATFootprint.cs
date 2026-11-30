using GAT;
using UnityEngine;

namespace family
{
	public class GATFootprint : MonoBehaviour
	{
		[SerializeField]
		private global::GAT.GAT gat;

		[SerializeField]
		private ComputeShader footprintComputeShader;

		[Header("Texture")]
		[SerializeField]
		private int textureResolution = 256;

		[SerializeField]
		private int worldSize = 128;

		[Header("Update Rates")]
		[SerializeField]
		private int footstepUpdateFrequency = 60;

		[SerializeField]
		private int clearFootstepFrequency = 30;

		[Header("Fade")]
		[SerializeField]
		private float footstepClearAlpha = 0.02f;

		[Header("Camera")]
		[SerializeField]
		private Transform trackCamera;

		[SerializeField]
		private MeshRenderer debugQuad;

		private ComputeBuffer _footprintBuffer;

		private Vector2Int _footprintTexelPos;

		private float _footstepAccumulator;

		private float _clearAccumulator;

		private int _paintKernel;

		private int _clearKernel;

		private int _shiftXKernel;

		private int _shiftYKernel;

		public float TexelSize => (float)worldSize / (float)textureResolution;

		private int largeNumber => 0;

		private void Awake()
		{
			CreateBuffer();
			_paintKernel = footprintComputeShader.FindKernel("PaintFootsteps");
			_clearKernel = footprintComputeShader.FindKernel("ClearFootsteps");
			_shiftXKernel = footprintComputeShader.FindKernel("ShiftFootstepsX");
			_shiftYKernel = footprintComputeShader.FindKernel("ShiftFootstepsY");
		}

		private void Update()
		{
			if (footprintComputeShader == null || gat == null || _footprintBuffer == null)
			{
				return;
			}
			UpdateCameraTracking();
			int num = worldSize / 2;
			float texelSize = TexelSize;
			Shader.SetGlobalVector(Constants.footprintAreaAAID, new Vector4((float)_footprintTexelPos.x * texelSize - (float)largeNumber - (float)num, (float)_footprintTexelPos.y * texelSize - (float)largeNumber - (float)num, 0f, 0f));
			Shader.SetGlobalVector(Constants.footprintAreaBBID, new Vector4((float)_footprintTexelPos.x * texelSize - (float)largeNumber + (float)num, (float)_footprintTexelPos.y * texelSize - (float)largeNumber + (float)num, 0f, 0f));
			_footstepAccumulator += Time.deltaTime;
			_clearAccumulator += Time.deltaTime;
			if (footstepUpdateFrequency > 0 && gat.instanceCount > 0)
			{
				float num2 = 1f / (float)footstepUpdateFrequency;
				if (_footstepAccumulator >= num2)
				{
					_footstepAccumulator -= num2;
					DispatchPaintFootsteps();
				}
			}
			if (clearFootstepFrequency > 0)
			{
				float num3 = 1f / (float)clearFootstepFrequency;
				if (_clearAccumulator >= num3)
				{
					_clearAccumulator -= num3;
					DispatchClearFootsteps();
				}
			}
		}

		private void OnDestroy()
		{
			ReleaseBuffer();
		}

		private void UpdateCameraTracking()
		{
			if (!(trackCamera == null))
			{
				Vector3 position = trackCamera.position;
				Vector2Int vector2Int = new Vector2Int(NearestTexel(position.x), NearestTexel(position.z)) - _footprintTexelPos;
				if (vector2Int.x != 0 || vector2Int.y != 0)
				{
					DispatchShiftFootsteps(-vector2Int.x, -vector2Int.y);
					_footprintTexelPos += new Vector2Int(vector2Int.x, vector2Int.y);
				}
			}
		}

		private void DispatchPaintFootsteps()
		{
			ComputeBuffer instanceMatricesBuffer = gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceVelocityBuffer = gat.GetInstanceVelocityBuffer();
			ComputeBuffer lastTimeOnGroundBuffer = gat.GetLastTimeOnGroundBuffer();
			if (instanceMatricesBuffer != null && instanceVelocityBuffer != null && lastTimeOnGroundBuffer != null)
			{
				footprintComputeShader.SetBuffer(_paintKernel, Constants.footprintBufferID, _footprintBuffer);
				footprintComputeShader.SetBuffer(_paintKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				footprintComputeShader.SetBuffer(_paintKernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
				footprintComputeShader.SetBuffer(_paintKernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
				footprintComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
				footprintComputeShader.SetFloat(Constants.currentTimeID, Time.time);
				footprintComputeShader.SetFloat(Constants.maxAirNavTimeID, global::GAT.GAT.maxAirNavTime);
				footprintComputeShader.SetInt(Constants.textureResolutionID, textureResolution);
				int threadGroupsX = (gat.instanceCount + 63) / 64;
				footprintComputeShader.Dispatch(_paintKernel, threadGroupsX, 1, 1);
			}
		}

		private void DispatchClearFootsteps()
		{
			footprintComputeShader.SetBuffer(_clearKernel, Constants.footprintBufferID, _footprintBuffer);
			footprintComputeShader.SetFloat(Constants.footstepClearAlphaID, footstepClearAlpha);
			footprintComputeShader.SetInt(Constants.textureResolutionID, textureResolution);
			int num = (textureResolution + 7) / 8;
			footprintComputeShader.Dispatch(_clearKernel, num, num, 1);
		}

		private void DispatchShiftFootsteps(int shiftX, int shiftZ)
		{
			if (shiftX != 0)
			{
				footprintComputeShader.SetBuffer(_shiftXKernel, Constants.footprintBufferID, _footprintBuffer);
				footprintComputeShader.SetInts(Constants.shiftPixelsID, shiftX, 0);
				footprintComputeShader.SetInt(Constants.textureResolutionID, textureResolution);
				int threadGroupsY = (textureResolution + 63) / 64;
				footprintComputeShader.Dispatch(_shiftXKernel, 1, threadGroupsY, 1);
			}
			if (shiftZ != 0)
			{
				footprintComputeShader.SetBuffer(_shiftYKernel, Constants.footprintBufferID, _footprintBuffer);
				footprintComputeShader.SetInts(Constants.shiftPixelsID, 0, shiftZ);
				footprintComputeShader.SetInt(Constants.textureResolutionID, textureResolution);
				int threadGroupsX = (textureResolution + 63) / 64;
				footprintComputeShader.Dispatch(_shiftYKernel, threadGroupsX, 1, 1);
			}
		}

		private void CreateBuffer()
		{
			ReleaseBuffer();
			int num = textureResolution * textureResolution;
			_footprintBuffer = new ComputeBuffer(num, 8);
			_footprintBuffer.SetData(new Vector2[num]);
			Shader.SetGlobalBuffer(Constants.footprintBufferID, _footprintBuffer);
			Shader.SetGlobalInt(Constants.textureResolutionID, textureResolution);
			if (trackCamera != null)
			{
				Vector3 position = trackCamera.position;
				_footprintTexelPos = new Vector2Int(NearestTexel(position.x), NearestTexel(position.z));
			}
		}

		private int NearestTexel(float worldCoord)
		{
			worldCoord += (float)largeNumber;
			return Mathf.FloorToInt(worldCoord / TexelSize);
		}

		private void ReleaseBuffer()
		{
			if (_footprintBuffer != null)
			{
				_footprintBuffer.Release();
				_footprintBuffer = null;
			}
		}
	}
}
