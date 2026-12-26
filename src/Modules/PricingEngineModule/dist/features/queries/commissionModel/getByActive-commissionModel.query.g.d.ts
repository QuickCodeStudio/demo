import { IQueryHandler } from '@nestjs/cqrs';
import { CommissionModelGetByActiveResponseDto } from '../../../dto/commissionModel.getByActive.response.dto.g';
import { CommissionModelRepository } from '../../../repositories/commissionModel.repository.g';
import { Response } from '@demo/common';
export declare class GetByActiveCommissionModelQuery {
    readonly isActive: boolean;
    readonly pageNumber?: number | undefined;
    readonly pageSize?: number | undefined;
    constructor(isActive: boolean, pageNumber?: number | undefined, pageSize?: number | undefined);
}
export declare class GetByActiveCommissionModelHandler implements IQueryHandler<GetByActiveCommissionModelQuery> {
    private readonly repository;
    constructor(repository: CommissionModelRepository);
    execute(query: GetByActiveCommissionModelQuery): Promise<Response<CommissionModelGetByActiveResponseDto[]>>;
}
