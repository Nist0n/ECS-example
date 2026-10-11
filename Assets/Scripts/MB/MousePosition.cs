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
            Ray ray = GetRay();
            if (ray.direction == Vector3.zero) return Vector3.zero;

            Plane plane = new Plane(Vector3.up, Vector3.zero);

            if (plane.Raycast(ray, out float distance))
            {
                return ray.GetPoint(distance);
            }
            return Vector3.zero;
        }

        public Ray GetRay()
        {
            if (Camera.main)
            {
                return Camera.main.ScreenPointToRay(Input.mousePosition);
            }
            return new Ray(Vector3.zero, Vector3.zero);
        }
        
        public bool LeftClickDown => Input.GetMouseButtonDown(0);
    }
}