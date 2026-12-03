from .helper import mark


def generate_early(world):
    mark(world, "generate_early")


def before_create_items(world):
    mark(world, "before_create_items")


def create_items(world, pool):
    mark(world, "create_items")
    world.test_plugin_pool_size = len(pool)


def fill_slot_data(world, slot_data):
    slot_data["test_plugin_steps"] = list(world.test_plugin_steps)
