#include "AttackRangeValidator.h"
#include "../../Gameplay/Map/MapManager.h"
#include <algorithm>
#include <cmath>
namespace EverWind::Gameplay
{
AttackRangeValidator::AttackRangeValidator(MapManager &state)
    : Validator("AttackRangeValidator"), world(state)
{
}

Error AttackRangeValidator::Validate(const ValidationContext &context) const
{
    if (!context.game)
    {
        return Error::BadRequest;
    }

    const auto &c = *context.game;

    auto skill = c.player.FindSkill(c.request.definition);

    if (skill && skill->definition->kind == SkillKind::Buff)
    {
        return Error::None;
    }

    auto target = world.Target(c.request.target, c.player.map);

    if (!target)
    {
        return Error::MissingTarget;
    }

    if (!skill)
    {
        return Error::BadRequest;
    }

    const auto &definition = *skill->definition;

    if (definition.ro)
    {
        const auto &point = c.request.position;

        // 대상 중심 RO의 생성점도 자동 접근과 같은 대상 반경을 허용한다.
        float centerReach = definition.reach + c.player.radius + (definition.requiresTarget ? target->radius : 0);

        if (!std::isfinite(point.x) || !std::isfinite(point.y) || !std::isfinite(point.z) || std::abs(point.y - c.player.p.y) > 10 || Distance(c.player.p, point) > centerReach)
        {
            return Error::OutOfRange;
        }
    }

    return world.InRange(c.player, *target, definition.reach)
               ? Error::None
               : Error::OutOfRange;
}
}
