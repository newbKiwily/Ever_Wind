#pragma once
#include "Protocol.h"
#include "Progression.h"
#include <cstdint>
#include <deque>
#include <functional>
#include <memory>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>
namespace EverWind::Gameplay
{
struct EntityStats
{
    int attack = 10, defence = 0;

    float moveSpeed = 4.5f;
};

struct ItemDefinition
{
    std::string key;

    int kind = 0, slot = 0, power = 0, gatherKey = 0, craftKey = 0;

    float heal = 0;
};

struct MonsterDefinition
{
    EntityStats stats;

    int visual = 0, experience = 10, attackSkill = 1;

    float attackCooldown = 1.8f, respawnSeconds = 10;
    float hp = 1000, radius = .45f;
};

struct ResourceDefinition
{
    int item = 0, capacity = 1;

    float radius = .25f, gatherTime = 2, refillDelay = 0;
};
}

namespace EverWind::Gameplay
{
struct QuestCondition
{
    int kind = 0, target = 0, required = 0;
};
}

namespace EverWind::Gameplay
{
struct QuestDefinition
{
    int id = 0;

    std::vector<QuestCondition> conditions;

    std::vector<std::pair<int, int>> rewards;
};
}

namespace EverWind::Gameplay
{
struct TutorialDefinition
{
    int id = 0, next = -1, eventKind = -1, target = -1;

    float minimumSeconds = 0, radius = 2;

    Vec3 position{};

    bool allowMove = true, allowAttack = true;
};

struct QuestProgress
{
    std::vector<int> counts;

    bool complete = false, claimed = false;
};
}

namespace EverWind::Gameplay
{
struct Recipe
{
    float duration;

    int output, count;

    std::vector<std::pair<int, int>> inputs;
};
}

namespace EverWind::Gameplay
{
enum class SkillKind : uint16_t
{
    SingleTarget,
    Ranged,
    Area,
    Buff
};

struct BuffStats
{
    double attack = 0, defence = 0, speed = 0;
};

struct Skill
{
    float duration, hit, reach, damage, cooldown, push;
    float ratio = -1, area = 0;

    SkillKind kind = SkillKind::SingleTarget;

    bool requiresTarget = true;

    std::vector<float> impacts;

    bool ro = false;

    float spawnDelay = 0;

    float buffDuration = 0;

    BuffStats buffStats;

    bool UsesRO() const { return kind == SkillKind::Area || ro; }
    size_t ImpactCount() const { return impacts.empty() ? 1 : impacts.size(); }
    float ImpactTime(size_t index) const { return impacts.empty() ? hit : impacts.at(index); }
};
}

namespace EverWind::Gameplay
{
struct Action
{
    uint64_t id = 0;

    ActionKind kind = ActionKind::None;

    int target = 0, definition = 0;

    double start = 0, end = 0, impact = 0;

    bool hit = false;
    bool cooldownStarted = false;

    size_t nextImpact = 0;

    Vec3 origin{}, center{};

    std::vector<std::vector<int>> targetsByHit;

    std::vector<bool> reported;
};
}

namespace EverWind::Gameplay
{
struct Box
{
    int id;

    float x, z, hx, hz;
};
}

namespace EverWind::Gameplay
{
struct Zone
{
    int id;

    Vec3 p;

    float radius;
};
}

namespace EverWind::Gameplay
{
struct HeightField
{
    float x = 0, z = 0, step = 1, flat = 0;

    int columns = 0, rows = 0;

    std::vector<float> samples;

    float Sample(float px, float pz) const;
};
}

namespace EverWind::Gameplay
{
struct AccountState
{
    bool loaded = false, hasPosition = false;

    int map = 0, tutorial = 0, attack = 10, defence = 3, characterClass = 0;

    GrowthState growth;

    float hp = 100, maxHp = 100, speed = 4.5f;

    Vec3 position{};

    std::unordered_map<int, int> inventory, equipment;

    std::unordered_map<int, QuestProgress> quests;
};
}

namespace EverWind::Gameplay
{
struct CachedRequest
{
    Request request;

    Event ack;
};
}
