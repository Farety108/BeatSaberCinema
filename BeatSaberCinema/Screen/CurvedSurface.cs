using System;
using UnityEngine;

namespace BeatSaberCinema
{
	//Loosely based on https://gist.github.com/mfav/8cdcc922d1a75d0a7a7abf5d46e23ef0

	[RequireComponent(typeof(MeshFilter))]
	[RequireComponent(typeof(MeshRenderer))]
	public class CurvedSurface : MonoBehaviour
	{
		private class MeshData
		{
			public Vector3[] Vertices { get; set; } = null!;
			public int[] Triangles { get; set; } = null!;
			public Vector2[] UVs { get; set; } = null!;
		}

		private const float MIN_CURVATURE = 0.0001f;
		private const int SUBSURFACE_COUNT_DEFAULT = 32;
		private const int SUBSURFACE_COUNT_MIN= 1;
		private const int SUBSURFACE_COUNT_MAX= 512;

		[NonSerialized] private Mesh? _mesh;
		[NonSerialized] private MeshData? _surface;
		private bool _meshYAxis;
		private float _radius;
		private float _distance;
		public float Distance
		{
			get => _distance;
			set
			{
				_distance = value;
				UpdateRadius();
				Generate();
			}
		}

		private float _width;
		public float Width
		{
			get => _width;
			set
			{
				_width = value;
				UpdateRadius();
			}
		}

		private float _height;
		public float Height
		{
			get => _height;
			set
			{
				_height = value;
				UpdateRadius();
			}
		}

		private float? _curvatureDegreesFixed;
		private float _curvatureDegreesAutomatic;
		private float CurvatureDegrees => _curvatureDegreesFixed ?? _curvatureDegreesAutomatic;

		private int _subsurfaceCount;
		private bool _curveYAxis;

		public void Initialize(float width, float height, float distance, float? curvatureDegrees, int? subsurfaces, bool? curveYAxis)
		{
			if (curvatureDegrees != null)
			{
				//Limit range and prevent infinities and div/0
				curvatureDegrees = Math.Max(MIN_CURVATURE, curvatureDegrees.Value);
				curvatureDegrees = Math.Min(360, curvatureDegrees.Value);
			}
			_curvatureDegreesFixed = curvatureDegrees;

			_subsurfaceCount = subsurfaces ?? SUBSURFACE_COUNT_DEFAULT;
			_subsurfaceCount = Mathf.Clamp(_subsurfaceCount, SUBSURFACE_COUNT_MIN, SUBSURFACE_COUNT_MAX);

			_curveYAxis = curveYAxis ?? false;

			_width = width;
			_height = height;
			_distance = distance;
			UpdateRadius();
		}

		private void Update()
		{
			if (_curvatureDegreesFixed.HasValue || !SettingsStore.Instance.CurvedScreen || _subsurfaceCount == 0) return;
			var distance = transform.position.magnitude;
			if (Math.Abs(_distance - distance) < 0.01f)
			{
				return;
			}

			Distance = distance;
		}

		private void UpdateRadius()
		{
			var length = _curveYAxis ? Height : Width;
			_curvatureDegreesAutomatic = MIN_CURVATURE;
			if (_curvatureDegreesFixed != null || !SettingsStore.Instance.CurvedScreen)
			{
				_radius = (float) (GetCircleFraction() / (2 * Math.PI)) * length;
			}
			else
			{
				_radius = Distance;
				_curvatureDegreesAutomatic = (float) (360/(((2 * Math.PI) * _radius) / length));
			}
		}

		private float GetCircleFraction()
		{
			var circleFraction = float.MaxValue;
			if (CurvatureDegrees > 0)
			{
				circleFraction = 360f / CurvatureDegrees;
			}

			return circleFraction;
		}

		public void Generate()
		{
			if (_subsurfaceCount == 0) return;
			if (!_mesh)
			{
				_mesh = new Mesh();
				_mesh.MarkDynamic();
				GetComponent<MeshFilter>().sharedMesh = _mesh;
				_surface = null;
			}

			bool rebuild = _surface == null || _surface.Triangles.Length != _subsurfaceCount * 6;
			if (rebuild)
			{
				_surface = new MeshData
				{
					Vertices = new Vector3[(_subsurfaceCount + 1) * 2],
					UVs = new Vector2[(_subsurfaceCount + 1) * 2],
					Triangles = new int[_subsurfaceCount * 6]
				};
				int index = 0;
				for (int i = 0; i < _subsurfaceCount; i++) ConnectVertices(_surface, i, ref index);
				_mesh!.Clear();
			}

			var data = _surface!;
			bool updateUV = rebuild || _meshYAxis != _curveYAxis;
			for (int i = 0; i <= _subsurfaceCount; i++) GenerateVertexPair(data, i, updateUV);
			_mesh!.vertices = data.Vertices;
			if (rebuild) _mesh.triangles = data.Triangles;
			else _mesh.RecalculateBounds();
			if (updateUV) _mesh.SetUVs(0, data.UVs);
			_meshYAxis = _curveYAxis;
		}

		private void OnDestroy()
		{
			if (_mesh) Destroy(_mesh);
		}

		private void GenerateVertexPair(MeshData surface, int i, bool updateUV)
		{
			var segmentDistance = ((float)i) / _subsurfaceCount;
			var arcDegrees = CurvatureDegrees  * Mathf.Deg2Rad;
			var theta = -0.5f + segmentDistance;


			var z = (Mathf.Cos(theta * arcDegrees) * _radius) - _radius;
			var uv = segmentDistance;

			if (_curveYAxis)
			{
				var x = Width / 2f;
				var y = Mathf.Sin(theta * arcDegrees) * _radius;
				surface.Vertices[i + _subsurfaceCount + 1] = new Vector3(x, y, z);
				surface.Vertices[i] = new Vector3(-x, y, z);
				if (!updateUV) return;
				surface.UVs[i + _subsurfaceCount + 1] = new Vector2(1, uv);
				surface.UVs[i] = new Vector2(0, uv);
			}
			else
			{
				var x = Mathf.Sin(theta * arcDegrees) * _radius;
				var y = Height / 2f;
				surface.Vertices[i] = new Vector3(x, y, z);
				surface.Vertices[i + _subsurfaceCount + 1] = new Vector3(x, -y, z);
				surface.UVs[i] = new Vector2(uv, 1);
				if (!updateUV) return;
				surface.UVs[i + _subsurfaceCount + 1] = new Vector2(uv, 0);
			}


		}

		private void ConnectVertices(MeshData surface, int i, ref int j)
		{
			//Left triangle
			surface.Triangles[j++] = i;
			surface.Triangles[j++] = i + 1;
			surface.Triangles[j++] = i + _subsurfaceCount + 1;

			//Right triangle
			surface.Triangles[j++] = i + 1;
			surface.Triangles[j++] = i + _subsurfaceCount + 2;
			surface.Triangles[j++] = i + _subsurfaceCount + 1;
		}
	}
}