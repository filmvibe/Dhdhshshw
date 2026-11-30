using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class UILineRenderer : MaskableGraphic
{
	private readonly List<UILine> lines = new List<UILine>();

	private readonly List<UIVertex> cachedVertices = new List<UIVertex>();

	private readonly List<int> cachedTriangles = new List<int>();

	[SerializeField]
	private Texture m_Texture;

	[SerializeField]
	private float m_uScale = 1f;

	private bool meshDirty = true;

	public Texture texture
	{
		get
		{
			return m_Texture;
		}
		set
		{
			if (!(m_Texture == value))
			{
				m_Texture = value;
				SetMaterialDirty();
				SetVerticesDirty();
			}
		}
	}

	public float uScale
	{
		get
		{
			return m_uScale;
		}
		set
		{
			m_uScale = value;
			SetVerticesDirty();
		}
	}

	public override Texture mainTexture
	{
		get
		{
			if (!(m_Texture == null))
			{
				return m_Texture;
			}
			return Graphic.s_WhiteTexture;
		}
	}

	protected override void OnEnable()
	{
		base.OnEnable();
		SetMaterialDirty();
	}

	public UILine AddLine(Vector2 a, Vector2 b, Color aColor, Color bColor, float width = 1f, float vMin = 0f, float vMax = 1f)
	{
		UILine uILine = new UILine(a, b, aColor, bColor, width, vMin, vMax);
		lines.Add(uILine);
		meshDirty = true;
		SetVerticesDirty();
		return uILine;
	}

	public void RemoveLine(UILine line)
	{
		if (line != null && lines.Remove(line))
		{
			meshDirty = true;
			SetVerticesDirty();
		}
	}

	public void Clear()
	{
		if (lines.Count > 0)
		{
			lines.Clear();
			meshDirty = true;
			SetVerticesDirty();
		}
	}

	public void SetLinesDirty()
	{
		meshDirty = true;
		SetVerticesDirty();
	}

	private void RefreshCache()
	{
		if (!meshDirty)
		{
			return;
		}
		cachedVertices.Clear();
		cachedTriangles.Clear();
		int startVertexIndex = 0;
		foreach (UILine line in lines)
		{
			AddLineToMesh(line, cachedVertices, ref startVertexIndex, cachedTriangles);
		}
		meshDirty = false;
	}

	protected override void OnPopulateMesh(VertexHelper vh)
	{
		if (meshDirty)
		{
			RefreshCache();
		}
		vh.Clear();
		vh.AddUIVertexStream(cachedVertices, cachedTriangles);
	}

	protected override void UpdateMaterial()
	{
		base.UpdateMaterial();
		if (materialForRendering != null && mainTexture != null)
		{
			materialForRendering.mainTexture = mainTexture;
			materialForRendering.SetFloat(Constants.uScaleID, m_uScale);
		}
	}

	private void AddLineToMesh(UILine line, List<UIVertex> vertices, ref int startVertexIndex, List<int> triangles)
	{
		Vector2 a = line.a;
		Vector2 b = line.b;
		float num = line.width * 0.5f;
		Vector2 vector = b - a;
		float magnitude = vector.magnitude;
		if (!(magnitude < 0.001f))
		{
			vector /= magnitude;
			Vector2 vector2 = new Vector2(0f - vector.y, vector.x) * num;
			Vector2 vector3 = a - vector2;
			Vector2 vector4 = a + vector2;
			Vector2 vector5 = b + vector2;
			Vector2 vector6 = b - vector2;
			Color32 color = line.aColor;
			Color32 color2 = line.bColor;
			UIVertex item = new UIVertex
			{
				position = new Vector3(vector3.x, vector3.y),
				color = color,
				uv0 = new Vector2(0f, line.vMin)
			};
			vertices.Add(item);
			item.position = new Vector3(vector4.x, vector4.y);
			item.color = color;
			item.uv0 = new Vector2(0f, line.vMax);
			vertices.Add(item);
			item.position = new Vector3(vector5.x, vector5.y);
			item.color = color2;
			item.uv0 = new Vector2(magnitude, line.vMax);
			vertices.Add(item);
			item.position = new Vector3(vector6.x, vector6.y);
			item.color = color2;
			item.uv0 = new Vector2(magnitude, line.vMin);
			vertices.Add(item);
			int num2 = startVertexIndex;
			triangles.Add(num2);
			triangles.Add(num2 + 1);
			triangles.Add(num2 + 2);
			triangles.Add(num2);
			triangles.Add(num2 + 2);
			triangles.Add(num2 + 3);
			startVertexIndex += 4;
		}
	}
}
