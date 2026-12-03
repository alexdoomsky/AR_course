
using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class PlaneSnapshot
{
    public string id;

    public Vector3 position;

    public Quaternion rotation;

    public Vector3 normal;

    public Vector3 cameraPosition;

    public bool hasCameraPosition;

    public PlaneSnapshot()
    {
    }

    public PlaneSnapshot(
        string id,
        Vector3 position,
        Quaternion rotation,
        Vector3 normal)
    {
        this.id = id;
        this.position = position;
        this.rotation = rotation;
        this.normal = normal.normalized;
        hasCameraPosition = false;
    }

    public PlaneSnapshot(
        string id,
        Vector3 position,
        Quaternion rotation,
        Vector3 normal,
        Vector3 cameraPosition)
    {
        this.id = id;
        this.position = position;
        this.rotation = rotation;
        this.normal = normal.normalized;
        this.cameraPosition = cameraPosition;
        hasCameraPosition = true;
    }

    public bool IsValid()
    {
        return !string.IsNullOrEmpty(id)
        && normal.sqrMagnitude > 0.0001f
        && Quaternion.Dot(rotation, rotation) > 0.0001f;
    }
}

[Serializable]
public class RoomScanData
{
    public PlaneSnapshot floor;

    public List<PlaneSnapshot> walls = new();

    public bool HasFloor =>
    floor != null && floor.IsValid();

    public int WallCount =>
    walls != null ? walls.Count : 0;

    public void SetFloor(PlaneSnapshot snapshot)
    {
        if (snapshot == null || !snapshot.IsValid())
        {
            Debug.LogWarning(
                "Cannot set floor: snapshot is null or invalid."
            );

            return;
        }

        floor = snapshot;
    }

    public void AddWall(PlaneSnapshot snapshot)
    {
        if (snapshot == null || !snapshot.IsValid())
        {
            Debug.LogWarning(
                "Cannot add wall: snapshot is null or invalid."
            );

            return;
        }

        if (walls == null)
            walls = new List<PlaneSnapshot>();

        walls.Add(snapshot);
    }

    public void ReplaceWall(int index, PlaneSnapshot snapshot)
    {
        if (snapshot == null || !snapshot.IsValid())
        {
            Debug.LogWarning(
                "Cannot replace wall: snapshot is null or invalid."
            );

            return;
        }

        if (walls == null || index < 0 || index >= walls.Count)
            return;

        walls[index] = snapshot;
    }

    public PlaneSnapshot GetWall(int index)
    {
        if (walls == null || index < 0 || index >= walls.Count)
            return null;

        return walls[index];
    }
}
