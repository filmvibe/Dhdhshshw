using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GridHelper : MonoBehaviour
	{
		[SerializeField]
		private Material buildPlanHeightfieldMaterial;

		[SerializeField]
		private Mesh buildPlanHeightfieldMesh;

		[SerializeField]
		private float fadeOutDuration = 0.5f;

		private const float MinFadeDuration = 0.0001f;

		private bool isVisible;

		private float alpha;

		private void Awake()
		{
			Bounds bounds = new Bounds(Vector3.zero, new Vector3(2047f, 256f, 2047f));
			if (buildPlanHeightfieldMesh != null)
			{
				buildPlanHeightfieldMesh.bounds = bounds;
			}
			alpha = 0f;
			isVisible = false;
			ApplyAlpha();
			SetCornerColor(Color.clear);
			SetTargetCornerPos(Vector3.zero);
		}

		private void LateUpdate()
		{
			if (buildPlanHeightfieldMesh == null || buildPlanHeightfieldMaterial == null)
			{
				return;
			}
			if (isVisible)
			{
				if (alpha < 1f)
				{
					alpha = 1f;
					ApplyAlpha();
				}
			}
			else if (alpha > 0f)
			{
				alpha = Mathf.MoveTowards(alpha, 0f, Time.deltaTime / Mathf.Max(0.0001f, fadeOutDuration));
				ApplyAlpha();
				if (alpha <= 0f)
				{
					base.enabled = false;
					return;
				}
			}
			if (!(alpha <= 0f))
			{
				Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(base.transform.position.x, 0f, base.transform.position.z), Quaternion.identity, Vector3.one);
				Graphics.DrawMesh(buildPlanHeightfieldMesh, matrix, buildPlanHeightfieldMaterial, 0, null, 0, null, ShadowCastingMode.Off, receiveShadows: true);
			}
		}

		public void OnDisable()
		{
			isVisible = false;
			alpha = 0f;
			if (buildPlanHeightfieldMaterial != null)
			{
				buildPlanHeightfieldMaterial.SetColor(Constants.cornerColorID, Color.clear);
				buildPlanHeightfieldMaterial.SetVector(Constants.targetCornerPosID, Vector4.zero);
				buildPlanHeightfieldMaterial.SetFloat(Constants.alphaID, 0f);
			}
		}

		public void SetVisible(bool visible)
		{
			if (visible && !base.enabled)
			{
				base.enabled = true;
			}
			isVisible = visible;
			if (visible)
			{
				alpha = 1f;
				ApplyAlpha();
			}
		}

		public void SetEnableHeightLines(bool enable)
		{
			if (!(buildPlanHeightfieldMaterial == null))
			{
				buildPlanHeightfieldMaterial.SetFloat(Constants.enableHeightLinesID, enable ? 1f : 0f);
			}
		}

		public void SetCornerColor(Color cornerColor)
		{
			if (!(buildPlanHeightfieldMaterial == null))
			{
				buildPlanHeightfieldMaterial.SetColor(Constants.cornerColorID, cornerColor);
			}
		}

		public void SetTargetCornerPos(Vector3 worldPos)
		{
			if (!(buildPlanHeightfieldMaterial == null))
			{
				buildPlanHeightfieldMaterial.SetVector(Constants.targetCornerPosID, new Vector4(worldPos.x, worldPos.y, worldPos.z, 1f));
			}
		}

		private void ApplyAlpha()
		{
			if (!(buildPlanHeightfieldMaterial == null))
			{
				buildPlanHeightfieldMaterial.SetFloat(Constants.alphaID, alpha);
			}
		}
	}
}
