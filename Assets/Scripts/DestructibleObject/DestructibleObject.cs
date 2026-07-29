using UnityEngine;

namespace IndieKit
{
    public class DestructibleObject : MonoBehaviour, IDamageable
    {
        [SerializeField]
        private float health = 1f;

        [SerializeField]
        private GameObject DebrisPrefab;

        public void ApplyDamage(float damage)
        {
            health -= damage;

            if (health <= 0f)
            {
                if (DebrisPrefab != null)
                {
                    GameObject debris = Instantiate(
                        DebrisPrefab,
                        transform.position,
                        transform.rotation
                    );

                    debris.transform.localScale = transform.localScale;
                }

                Destroy(gameObject);
            }
        }
    }
}
