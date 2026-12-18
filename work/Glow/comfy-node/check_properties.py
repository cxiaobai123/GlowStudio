"""Run inside the local ComfyUI Python environment after putting ComfyUI on sys.path."""
import random
import unittest

import torch

from __init__ import apply_clicked_components


class CorrectionProperties(unittest.TestCase):
    def test_unrelated_changes_are_rejected(self):
        randomizer = random.Random(43144)
        for _ in range(60):
            h, w = randomizer.randint(24, 80), randomizer.randint(24, 80)
            prior = torch.zeros(h, w)
            candidate = torch.ones(h, w, dtype=torch.bool)
            y, x = randomizer.randrange(h), randomizer.randrange(w)
            corrected = apply_clicked_components(prior, candidate, [(y, x, True)])
            changed = torch.nonzero(corrected != prior)
            radius = max(2, round(min(h, w) * .18))
            self.assertTrue(torch.all(((changed - torch.tensor([y, x])) ** 2).sum(dim=1) <= radius ** 2))
            self.assertEqual(corrected[y, x].item(), 1)

    def test_satisfied_and_unsupported_clicks_are_exact(self):
        prior = torch.zeros(20, 30)
        prior[5:10, 5:10] = .8
        candidate = torch.ones(20, 30, dtype=torch.bool)
        for clicks in ([], [(7, 7, True)], [(7, 7, False)]):
            self.assertTrue(torch.equal(prior, apply_clicked_components(prior, candidate, clicks)))


if __name__ == "__main__":
    unittest.main()
