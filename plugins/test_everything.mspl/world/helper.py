def mark(world, step):
    if not hasattr(world, "test_plugin_steps"):
        world.test_plugin_steps = []
    world.test_plugin_steps.append(step)
