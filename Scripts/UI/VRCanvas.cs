using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Utils;

public class VRCanvas : MonoBehaviour {
    [SerializeField] private Button pinButton;
    [SerializeField] private CarryCanvas carryCanvas;
    [SerializeField] public float distance = 1.5f;
    [SerializeField] public float speed = 10f;
    
    private Transform cameraTransform;
    private bool isPinned;


    private void Awake() {
        pinButton?.onClick.AddListener(() => {
            isPinned = !isPinned;
            carryCanvas.AllowPickup = isPinned;
        });
    }

    private void Start() {
        cameraTransform = Camera.main.transform;
        transform.position = CalculatePosition();
    }

    private void Update() {
        if(isPinned && carryCanvas) {
            carryCanvas.transform.LookAt(Camera.main.transform);
            carryCanvas.transform.Rotate(0, 180, 0);
            carryCanvas.transform.rotation = Quaternion.Euler(0, carryCanvas.transform.rotation.eulerAngles.y, 0);
        }
        else {
            MoveInFrontOfCamera();
            RotateTowardsCamera();
        }
    }

    private void MoveInFrontOfCamera() {
        var pos = CalculatePosition();
        var distance = Vector3.Distance(transform.position, pos);
        transform.position = Vector3.MoveTowards(transform.position, pos, speed * distance * Time.deltaTime);
    }

    private void RotateTowardsCamera() {
        transform.rotation = Quaternion.LookRotation(transform.position - cameraTransform.position);
    }

    private Vector3 CalculatePosition() {
        return cameraTransform.position + cameraTransform.forward * distance;
    }
}

