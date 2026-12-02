using UnityEngine;

namespace EverWind.Gameplay
{
// Visual only: experience is already awarded by the server.
[RequireComponent(typeof(ParticleSystem))]
public sealed class ExperienceParticles : MonoBehaviour
{
    private const float ScatterTime = .4f, AttractionRampTime = 1.2f;
    private Transform target;
    private ParticleSystem particles;
    private ParticleSystemForceField attraction;
    private ParticleSystem.Particle[] buffer;
    private float elapsed;

    public void Begin(Transform recipient)
    {
        target = recipient;
        elapsed = 0;
        particles = GetComponent<ParticleSystem>();
        attraction = GetComponentInChildren<ParticleSystemForceField>();
        if (target == null || attraction == null) { Destroy(gameObject); return; }
        buffer = new ParticleSystem.Particle[particles.main.maxParticles];
        var forces = particles.externalForces;
        forces.enabled = true;
        forces.influenceFilter = ParticleSystemGameObjectFilter.List;
        forces.RemoveAllInfluences();
        forces.AddInfluence(attraction);
        forces.multiplier = 0;
        var speed = particles.limitVelocityOverLifetime;
        speed.enabled = true;
        speed.dampen = 1;
        speed.limit = 2;
        attraction.transform.position = target.position + Vector3.up;
        particles.Play();
        Destroy(gameObject, 6);
    }

    private void LateUpdate()
    {
        if (particles == null) return;
        if (target == null || !target.gameObject.activeInHierarchy) { Destroy(gameObject); return; }
        elapsed += Time.deltaTime;
        Vector3 destination = target.position + Vector3.up;
        attraction.transform.position = destination;
        attraction.endRange = Vector3.Distance(transform.position, destination) + 10;
        var forces = particles.externalForces;
        // Spread first, then increase the pull gradually towards the player's point.
        float pull = Mathf.Clamp01((elapsed - ScatterTime) / AttractionRampTime);
        forces.multiplier = pull * pull * 2;
        var speed = particles.limitVelocityOverLifetime;
        speed.limit = Mathf.Lerp(2, 18, pull);
        int count = particles.GetParticles(buffer);
        for (int i = 0; i < count; ++i)
            if (elapsed >= ScatterTime && (buffer[i].position - destination).sqrMagnitude < .16f)
                buffer[i].remainingLifetime = 0;
        particles.SetParticles(buffer, count);
        if (!particles.IsAlive()) Destroy(gameObject);
    }
}
}
