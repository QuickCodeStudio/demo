import { KeyObject } from 'crypto';
import { NestMiddleware } from '@nestjs/common';
import { NextFunction, Request, Response } from 'express';
export declare class GatewayJwtMiddleware implements NestMiddleware {
    private readonly logger;
    private readonly publicKey;
    private readonly issuer;
    private readonly audiences;
    constructor();
    use(req: Request, res: Response, next: NextFunction): void;
}
export declare function toJwtAudience(audiences: string[]): string | [string, ...string[]] | undefined;
export declare function resolveValidAudiences(moduleName: string): string[];
export declare function loadPublicKey(): KeyObject | null;
export declare function createGatewayServiceToken(targetModuleName: string): Promise<string | null>;
