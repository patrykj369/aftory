<?php
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

declare(strict_types=1);

namespace Lab;

use Aftory\Collector\Collector;
use Twig\Environment;
use Twig\Loader\FilesystemLoader;

/** The PHP lab application (PSCP-109): a page made with Twig, and the collector as a vendor would add it. */
final class Shop
{
    private const VARIANT = 'baseline';

    public static function page(): string
    {
        $twig = new Environment(new FilesystemLoader(dirname(__DIR__) . '/templates'));
        return $twig->render('page.twig', ['variant' => self::VARIANT, 'twig' => Environment::VERSION, 'process' => getmypid()]);
    }

    public static function report(): void
    {
        Collector::start([
            'enabled' => true,
            'endpoint' => getenv('LAB_AFTORY'),
            'installationExternalId' => getenv('LAB_INSTALLATION_ID'),
            'nodeExternalId' => getenv('LAB_NODE_ID'),
            'applicationDirectory' => dirname(__DIR__),
            'heartbeatInterval' => 10,
        ]);
    }
}
