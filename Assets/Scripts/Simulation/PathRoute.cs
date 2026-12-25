using System.Collections.Generic;
using UnityEngine;

namespace TowerDefense.Simulation
{
    public sealed class PathRoute : MonoBehaviour
    {
        [SerializeField] private List<Vector3> waypoints = new();
        [SerializeField] private List<float> waypointHalfWidths = new();
        [SerializeField] private List<Vector3> secondaryWaypoints = new();
        [SerializeField] private List<float> secondaryWaypointHalfWidths = new();
        [SerializeField] private List<Vector3> tertiaryWaypoints = new();
        [SerializeField] private List<float> tertiaryWaypointHalfWidths = new();
        [SerializeField] private List<Vector3> quaternaryWaypoints = new();
        [SerializeField] private List<float> quaternaryWaypointHalfWidths = new();
        [SerializeField] private bool useSquareCorners;

        public IReadOnlyList<Vector3> Waypoints => waypoints;
        public IReadOnlyList<float> WaypointHalfWidths => waypointHalfWidths;
        public IReadOnlyList<Vector3> SecondaryWaypoints => secondaryWaypoints;
        public IReadOnlyList<float> SecondaryWaypointHalfWidths => secondaryWaypointHalfWidths;
        public IReadOnlyList<Vector3> TertiaryWaypoints => tertiaryWaypoints;
        public IReadOnlyList<float> TertiaryWaypointHalfWidths => tertiaryWaypointHalfWidths;
        public IReadOnlyList<Vector3> QuaternaryWaypoints => quaternaryWaypoints;
        public IReadOnlyList<float> QuaternaryWaypointHalfWidths => quaternaryWaypointHalfWidths;
        public bool UseSquareCorners => useSquareCorners;
        public float TotalLength { get; private set; }
        public float SecondaryLength { get; private set; }
        public float TertiaryLength { get; private set; }
        public float QuaternaryLength { get; private set; }
        public bool HasUsableRoute => waypoints.Count > 1;
        public Vector3 StartPoint => waypoints.Count > 0 ? waypoints[0] : transform.position;
        public Vector3 EndPoint => waypoints.Count > 0 ? waypoints[^1] : transform.position;

        public bool IsInsideCorridor(Vector3 position, float extraRadius = 0f)
        {
            return IsInsideRouteCorridor(position, waypoints, waypointHalfWidths, extraRadius) ||
                   IsInsideRouteCorridor(position, secondaryWaypoints, secondaryWaypointHalfWidths, extraRadius) ||
                   IsInsideRouteCorridor(position, tertiaryWaypoints, tertiaryWaypointHalfWidths, extraRadius) ||
                   IsInsideRouteCorridor(position, quaternaryWaypoints, quaternaryWaypointHalfWidths, extraRadius) ||
                   useSquareCorners &&
                   (IsInsideSquareCorner(position, waypoints, waypointHalfWidths, extraRadius) ||
                    IsInsideSquareCorner(position, secondaryWaypoints, secondaryWaypointHalfWidths, extraRadius) ||
                    IsInsideSquareCorner(position, tertiaryWaypoints, tertiaryWaypointHalfWidths, extraRadius) ||
                    IsInsideSquareCorner(position, quaternaryWaypoints, quaternaryWaypointHalfWidths, extraRadius));
        }

        public void SetSquareCorners(bool enabled)
        {
            useSquareCorners = enabled;
        }

        private void Awake()
        {
            RecalculateLength();
        }

        public void SetWaypoints(IEnumerable<Vector3> points, IReadOnlyList<float> fullWidths = null)
        {
            waypoints.Clear();
            waypoints.AddRange(points);
            SetHalfWidths(waypointHalfWidths, waypoints.Count, fullWidths);
            RecalculateLength();
        }

        public void SetSecondaryWaypoints(IEnumerable<Vector3> points, IReadOnlyList<float> fullWidths = null)
        {
            secondaryWaypoints.Clear();
            if (points != null)
            {
                secondaryWaypoints.AddRange(points);
            }
            SetHalfWidths(secondaryWaypointHalfWidths, secondaryWaypoints.Count, fullWidths);
            RecalculateLength();
        }

        public void SetTertiaryWaypoints(IEnumerable<Vector3> points, IReadOnlyList<float> fullWidths = null)
        {
            tertiaryWaypoints.Clear();
            if (points != null)
            {
                tertiaryWaypoints.AddRange(points);
            }
            SetHalfWidths(tertiaryWaypointHalfWidths, tertiaryWaypoints.Count, fullWidths);
            RecalculateLength();
        }

        public void SetQuaternaryWaypoints(IEnumerable<Vector3> points, IReadOnlyList<float> fullWidths = null)
        {
            quaternaryWaypoints.Clear();
            if (points != null)
            {
                quaternaryWaypoints.AddRange(points);
            }
            SetHalfWidths(quaternaryWaypointHalfWidths, quaternaryWaypoints.Count, fullWidths);
            RecalculateLength();
        }

        private static void SetHalfWidths(List<float> destination, int count, IReadOnlyList<float> fullWidths)
        {
            destination.Clear();
            if (fullWidths == null || fullWidths.Count != count)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                destination.Add(Mathf.Max(0.25f, fullWidths[i] * 0.5f));
            }
        }

        private static bool IsInsideRouteCorridor(
            Vector3 position,
            IReadOnlyList<Vector3> points,
            IReadOnlyList<float> halfWidths,
            float extraRadius)
        {
            if (points == null || points.Count < 2)
            {
                return false;
            }

            position.y = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var from = points[i - 1];
                var to = points[i];
                from.y = to.y = 0f;
                var segment = to - from;
                var segmentLengthSq = segment.sqrMagnitude;
                var t = segmentLengthSq > 0.0001f
                    ? Mathf.Clamp01(Vector3.Dot(position - from, segment) / segmentLengthSq)
                    : 0f;
                var fromHalfWidth = halfWidths != null && halfWidths.Count == points.Count
                    ? halfWidths[i - 1]
                    : 2.7f;
                var toHalfWidth = halfWidths != null && halfWidths.Count == points.Count
                    ? halfWidths[i]
                    : 2.7f;
                var radius = Mathf.Max(0f, Mathf.Lerp(fromHalfWidth, toHalfWidth, t) + extraRadius);
                var nearest = from + segment * t;
                if ((position - nearest).sqrMagnitude <= radius * radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsInsideSquareCorner(
            Vector3 position,
            IReadOnlyList<Vector3> points,
            IReadOnlyList<float> halfWidths,
            float extraRadius)
        {
            if (points == null || points.Count < 3)
            {
                return false;
            }

            for (var i = 1; i < points.Count - 1; i++)
            {
                var radius = Mathf.Max(0f,
                    (halfWidths != null && halfWidths.Count == points.Count ? halfWidths[i] : 2.7f) + extraRadius);
                if (Mathf.Abs(position.x - points[i].x) <= radius &&
                    Mathf.Abs(position.z - points[i].z) <= radius)
                {
                    return true;
                }
            }

            return false;
        }

        public Vector3 Sample(float distance)
        {
            if (waypoints.Count == 0)
            {
                return transform.position;
            }

            return PathSampler.Sample(waypoints, distance);
        }

        public IReadOnlyList<Vector3> GetBranchWaypoints(int branchIndex)
        {
            return branchIndex switch
            {
                1 when secondaryWaypoints.Count > 1 => secondaryWaypoints,
                2 when tertiaryWaypoints.Count > 1 => tertiaryWaypoints,
                3 when quaternaryWaypoints.Count > 1 => quaternaryWaypoints,
                _ => waypoints
            };
        }

        public float GetBranchLength(int branchIndex)
        {
            return branchIndex switch
            {
                1 when secondaryWaypoints.Count > 1 => SecondaryLength,
                2 when tertiaryWaypoints.Count > 1 => TertiaryLength,
                3 when quaternaryWaypoints.Count > 1 => QuaternaryLength,
                _ => TotalLength
            };
        }

        public Vector3 SampleBranch(int branchIndex, float distance)
        {
            var points = GetBranchWaypoints(branchIndex);
            if (points == null || points.Count == 0)
            {
                return transform.position;
            }

            return PathSampler.Sample(points, distance);
        }

        public float EstimateBranchDistance(int branchIndex, Vector3 position, out float distanceSqToRoad)
        {
            var points = GetBranchWaypoints(branchIndex);
            distanceSqToRoad = float.PositiveInfinity;
            if (points == null || points.Count < 2)
            {
                return 0f;
            }

            var traveled = 0f;
            var bestAlong = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var from = points[i - 1];
                var to = points[i];
                var dx = to.x - from.x;
                var dz = to.z - from.z;
                var segLenSq = dx * dx + dz * dz;
                var segLen = Mathf.Sqrt(segLenSq);
                if (segLenSq <= 0.0001f)
                {
                    continue;
                }

                var t = Mathf.Clamp01(((position.x - from.x) * dx + (position.z - from.z) * dz) / segLenSq);
                var projX = from.x + dx * t;
                var projZ = from.z + dz * t;
                var offX = position.x - projX;
                var offZ = position.z - projZ;
                var distSq = offX * offX + offZ * offZ;
                if (distSq < distanceSqToRoad)
                {
                    distanceSqToRoad = distSq;
                    bestAlong = traveled + segLen * t;
                }

                traveled += segLen;
            }

            return bestAlong;
        }

        public void CollectEligibleBranches(Vector3 position, List<int> results, float tolerance = 1.5f)
        {
            results.Clear();
            var minDist = float.PositiveInfinity;
            var d0 = float.PositiveInfinity;
            var d1 = float.PositiveInfinity;
            var d2 = float.PositiveInfinity;
            var d3 = float.PositiveInfinity;

            if (waypoints.Count > 1)
            {
                EstimateBranchDistance(0, position, out var sq);
                d0 = Mathf.Sqrt(sq);
                minDist = Mathf.Min(minDist, d0);
            }

            if (secondaryWaypoints.Count > 1)
            {
                EstimateBranchDistance(1, position, out var sq);
                d1 = Mathf.Sqrt(sq);
                minDist = Mathf.Min(minDist, d1);
            }

            if (tertiaryWaypoints.Count > 1)
            {
                EstimateBranchDistance(2, position, out var sq);
                d2 = Mathf.Sqrt(sq);
                minDist = Mathf.Min(minDist, d2);
            }

            if (quaternaryWaypoints.Count > 1)
            {
                EstimateBranchDistance(3, position, out var sq);
                d3 = Mathf.Sqrt(sq);
                minDist = Mathf.Min(minDist, d3);
            }

            if (float.IsInfinity(minDist))
            {
                return;
            }

            var cutoff = minDist + Mathf.Max(0f, tolerance);
            if (d0 <= cutoff)
            {
                results.Add(0);
            }

            if (d1 <= cutoff)
            {
                results.Add(1);
            }

            if (d2 <= cutoff)
            {
                results.Add(2);
            }

            if (d3 <= cutoff)
            {
                results.Add(3);
            }
        }

        public Vector3 GetNearestRoadPoint(Vector3 position, out Vector3 tangent)
        {
            var bestPoint = waypoints.Count > 0 ? waypoints[0] : position;
            var bestTangent = Vector3.forward;
            var bestDistanceSq = float.PositiveInfinity;
            FindNearestPointOnRoute(waypoints, position, Vector3.zero, ref bestPoint, ref bestTangent, ref bestDistanceSq);
            FindNearestPointOnRoute(secondaryWaypoints, position, Vector3.zero, ref bestPoint, ref bestTangent, ref bestDistanceSq);
            FindNearestPointOnRoute(tertiaryWaypoints, position, Vector3.zero, ref bestPoint, ref bestTangent, ref bestDistanceSq);
            FindNearestPointOnRoute(quaternaryWaypoints, position, Vector3.zero, ref bestPoint, ref bestTangent, ref bestDistanceSq);
            tangent = bestTangent.sqrMagnitude < 0.001f ? Vector3.forward : bestTangent.normalized;
            return bestPoint;
        }

        public Vector3 GetNearestRoadPointToward(Vector3 position, Vector3 target, out Vector3 tangent)
        {
            var bestPoint = waypoints.Count > 0 ? waypoints[0] : position;
            var bestTangent = Vector3.forward;
            var bestScore = float.PositiveInfinity;
            var directionToTarget = target - position;
            directionToTarget.y = 0f;
            if (directionToTarget.sqrMagnitude > 0.001f)
            {
                directionToTarget.Normalize();
            }

            FindNearestPointOnRoute(waypoints, position, directionToTarget, ref bestPoint, ref bestTangent, ref bestScore);
            FindNearestPointOnRoute(secondaryWaypoints, position, directionToTarget, ref bestPoint, ref bestTangent, ref bestScore);
            FindNearestPointOnRoute(tertiaryWaypoints, position, directionToTarget, ref bestPoint, ref bestTangent, ref bestScore);
            FindNearestPointOnRoute(quaternaryWaypoints, position, directionToTarget, ref bestPoint, ref bestTangent, ref bestScore);
            tangent = bestTangent.sqrMagnitude < 0.001f ? Vector3.forward : bestTangent.normalized;
            return bestPoint;
        }

        private static void FindNearestPointOnRoute(
            IReadOnlyList<Vector3> route,
            Vector3 position,
            Vector3 preferredDirection,
            ref Vector3 bestPoint,
            ref Vector3 bestTangent,
            ref float bestScore)
        {
            if (route == null || route.Count < 2)
            {
                return;
            }

            for (var i = 1; i < route.Count; i++)
            {
                var from = route[i - 1];
                var to = route[i];
                var segment = to - from;
                var segmentLengthSq = segment.sqrMagnitude;
                if (segmentLengthSq <= 0.001f)
                {
                    continue;
                }

                var t = Mathf.Clamp01(Vector3.Dot(position - from, segment) / segmentLengthSq);
                var point = from + segment * t;
                var distanceSq = (position - point).sqrMagnitude;
                var score = distanceSq;
                if (preferredDirection.sqrMagnitude > 0.001f)
                {
                    var tangent = segment.normalized;
                    score -= Mathf.Abs(Vector3.Dot(tangent, preferredDirection)) * 2.25f;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestPoint = point;
                    bestTangent = segment.normalized;
                }
            }
        }

        private void RecalculateLength()
        {
            TotalLength = PathSampler.GetLength(waypoints);
            SecondaryLength = secondaryWaypoints.Count > 1 ? PathSampler.GetLength(secondaryWaypoints) : 0f;
            TertiaryLength = tertiaryWaypoints.Count > 1 ? PathSampler.GetLength(tertiaryWaypoints) : 0f;
            QuaternaryLength = quaternaryWaypoints.Count > 1 ? PathSampler.GetLength(quaternaryWaypoints) : 0f;
        }
    }
}
