using System;
using System.Collections;
using UnityEngine;

public class WindTrail : MonoBehaviour
{
    private TrailRenderer lineRenderer;
    [SerializeField] private int numPoints;
    [SerializeField] private float timeBetween;

    private void Start()
    {
        lineRenderer = GetComponent<TrailRenderer>();
        lineRenderer.time = timeBetween;
    }
}
