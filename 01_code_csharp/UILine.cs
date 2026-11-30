using UnityEngine;

public class UILine
{
	public Vector2 a;

	public Vector2 b;

	public Color aColor;

	public Color bColor;

	public float width;

	public float vMin;

	public float vMax;

	public UILine(Vector2 a, Vector2 b, Color aColor, Color bColor, float width, float vMin, float vMax)
	{
		this.a = a;
		this.b = b;
		this.aColor = aColor;
		this.bColor = bColor;
		this.width = width;
		this.vMin = vMin;
		this.vMax = vMax;
	}
}
