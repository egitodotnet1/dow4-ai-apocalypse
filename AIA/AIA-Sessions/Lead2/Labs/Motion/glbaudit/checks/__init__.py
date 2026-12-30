"""The seven check families of section 3 of the contract.

Each module has a ``run(ctx)`` that examines everything the configuration asks
for and leaves records, measurements, observations and curves in ``ctx.recorder``.
The order and the names are those of ``engine.FAMILIES``.
"""
from . import clipping, contacts, locomotion, loops, motion, rotation, surfaces

RUNNERS = {
    "independent_motion": motion.run,
    "surfaces": surfaces.run,
    "contacts": contacts.run,
    "locomotion": locomotion.run,
    "loops": loops.run,
    "rotation_continuity": rotation.run,
    "clipping": clipping.run,
}
