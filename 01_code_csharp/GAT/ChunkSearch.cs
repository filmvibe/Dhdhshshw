namespace GAT
{
	public class ChunkSearch : ISortComparison
	{
		public readonly uint chunkCoordPacked;

		public readonly uint cost;

		public readonly uint floodGroup;

		public readonly ChunkSearch parent;

		public readonly Side parentSide;

		public readonly int heuristic;

		public readonly uint floodGroupCellPacked;

		public int sortValue => heuristic;

		public ChunkSearch(uint _chunkCoordPacked, uint _cost, uint _floodGroup, ChunkSearch _parent, Side _parentSide, int _heuristic, uint _floodGroupCellPacked)
		{
			chunkCoordPacked = _chunkCoordPacked;
			cost = _cost;
			floodGroup = _floodGroup;
			parent = _parent;
			parentSide = _parentSide;
			heuristic = _heuristic;
			floodGroupCellPacked = _floodGroupCellPacked;
		}
	}
}
