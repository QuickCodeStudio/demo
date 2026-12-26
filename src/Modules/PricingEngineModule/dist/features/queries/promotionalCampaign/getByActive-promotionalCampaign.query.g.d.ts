import { IQueryHandler } from '@nestjs/cqrs';
import { PromotionalCampaignGetByActiveResponseDto } from '../../../dto/promotionalCampaign.getByActive.response.dto.g';
import { PromotionalCampaignRepository } from '../../../repositories/promotionalCampaign.repository.g';
import { Response } from '@demo/common';
export declare class GetByActivePromotionalCampaignQuery {
    readonly isActive: boolean;
    readonly pageNumber?: number | undefined;
    readonly pageSize?: number | undefined;
    constructor(isActive: boolean, pageNumber?: number | undefined, pageSize?: number | undefined);
}
export declare class GetByActivePromotionalCampaignHandler implements IQueryHandler<GetByActivePromotionalCampaignQuery> {
    private readonly repository;
    constructor(repository: PromotionalCampaignRepository);
    execute(query: GetByActivePromotionalCampaignQuery): Promise<Response<PromotionalCampaignGetByActiveResponseDto[]>>;
}
