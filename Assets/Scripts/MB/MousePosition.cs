using System;
using UnityEngine;

namespace MB
{
    public class MousePosition : MonoBehaviour
    {
        public static MousePosition Instance;

        private void Awake()
        {
            Instance = this;
        }

        public Vector3 GetPosition()
        {
            if (Camera.main)
            {
                Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                
                Plane plane = new Plane(Vector3.up, Vector3.zero);

                if (plane.Raycast(ray, out float distance))
                {
                    return ray.GetPoint(distance);
                }
            }
            return Vector3.zero;
        }
    }
}
